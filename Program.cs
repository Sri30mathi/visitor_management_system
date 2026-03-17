using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using VisitorManagement.API.Data;
using VisitorManagement.API.Middleware;
using VisitorManagement.API.Services;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((ctx, lc) => lc
        .ReadFrom.Configuration(ctx.Configuration)
        .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
        .WriteTo.File("logs/api-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14));

    var dbProvider = builder.Configuration.GetValue<string>("UseDatabase", "SqlServer");

    if (dbProvider == "SqlServer")
    {
        var connStr = builder.Configuration.GetConnectionString("SqlServer")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:SqlServer in appsettings.json");

        builder.Services.AddDbContext<AppDbContext>(opts =>
            opts.UseSqlServer(connStr, sql =>
            {
                sql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null);
                sql.CommandTimeout(30);
            }));

        Log.Information("Database: SQL Server");
    }
    else
    {
        builder.Services.AddDbContext<AppDbContext>(opts =>
            opts.UseSqlite(builder.Configuration.GetConnectionString("SQLite") ?? "Data Source=visitor_management.db"));
        Log.Information("Database: SQLite");
    }

    var jwtKey = builder.Configuration["Jwt:Key"]
        ?? throw new InvalidOperationException("Jwt:Key is required in appsettings.json");

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(opts =>
        {
            opts.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateIssuer           = true,
                ValidIssuer              = builder.Configuration["Jwt:Issuer"],
                ValidateAudience         = true,
                ValidAudience            = builder.Configuration["Jwt:Audience"],
                ClockSkew                = TimeSpan.Zero,
            };
            opts.Events = new JwtBearerEvents
            {
                OnMessageReceived = ctx =>
                {
                    var t = ctx.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(t)) ctx.Token = t;
                    return Task.CompletedTask;
                }
            };
        });

    builder.Services.AddAuthorization();

    builder.Services.AddScoped<IJwtService,          JwtService>();
    builder.Services.AddScoped<IAuthService,         AuthService>();
    builder.Services.AddScoped<IVisitorService,      VisitorService>();
    builder.Services.AddScoped<IHostService,         HostService>();
    builder.Services.AddScoped<INotificationService, NotificationService>();
    builder.Services.AddHttpClient("WhatsApp");  // named client for Meta Cloud API

    builder.Services.AddControllers()
        .AddJsonOptions(o =>
        {
            o.JsonSerializerOptions.PropertyNamingPolicy =
                System.Text.Json.JsonNamingPolicy.CamelCase;
            o.JsonSerializerOptions.DefaultIgnoreCondition =
                System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
        });

    builder.Services.AddEndpointsApiExplorer();

    // ── CORS ──────────────────────────────────────────────────────────────────
    // AllowAll uses SetIsOriginAllowed (not AllowAnyOrigin) so it can be combined
    // with AllowCredentials — AllowAnyOrigin + AllowCredentials throws in ASP.NET Core.
    builder.Services.AddCors(opts =>
    {
        opts.AddPolicy("AllowAll", p => p
            .SetIsOriginAllowed(_ => true)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());

        opts.AddPolicy("Default", p => p
            .WithOrigins(builder.Configuration
                .GetSection("Cors:AllowedOrigins").Get<string[]>()
                ?? new[] { "http://localhost:3000", "http://localhost:8080" })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
    });

    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new OpenApiInfo
        {
            Title       = "Visitor Management API",
            Version     = "v1",
            Description = "Login: admin@corp.com / Admin@123  |  security@corp.com / Security@123"
        });
        c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization", Type = SecuritySchemeType.Http,
            Scheme = "Bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
            Description = "Enter: Bearer {your token}"
        });
        c.AddSecurityRequirement(new OpenApiSecurityRequirement
        {{
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }});
    });

    builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

    var app = builder.Build();

    app.UseMiddleware<ExceptionMiddleware>();
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Visitor Management API v1");
        c.RoutePrefix = string.Empty;
        c.DisplayRequestDuration();
        c.DefaultModelsExpandDepth(-1);
    });

    app.UseSerilogRequestLogging();

    // ── CORS before everything else ───────────────────────────────────────────
    // Must be before UseAuthentication and UseAuthorization so OPTIONS preflight
    // requests from Flutter Web (Chrome) get CORS headers and are not rejected.
    // Always use AllowAll — environment check was unreliable when
    // ASPNETCORE_ENVIRONMENT is not explicitly set.
    app.UseCors("AllowAll");

    // No UseHttpsRedirection — Flutter Web runs on http://localhost and a redirect
    // to https:// strips the CORS headers, causing "Cannot connect" in the app.

    app.UseAuthentication();
    app.UseAuthorization();
    app.MapHealthChecks("/health");
    app.MapControllers();

    // ── DATABASE STARTUP ──────────────────────────────────────
    using (var scope = app.Services.CreateScope())
    {
        var db     = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

        try
        {
            logger.LogInformation("Testing database connection...");

            if (!await db.Database.CanConnectAsync())
                throw new Exception("Cannot connect to VisitorManagementDB. Check connection string.");

            logger.LogInformation("Connection OK.");

            await DatabaseSeeder.SeedAsync(db, logger);

            var users    = await db.Users.CountAsync();
            var hosts    = await db.Hosts.CountAsync();
            var visitors = await db.VisitorEntries.CountAsync();
            logger.LogInformation("DB ready — Users:{U} | Hosts:{H} | Visitors:{V}", users, hosts, visitors);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "DB startup error: {Message}", ex.Message);
            throw;
        }
    }

    Log.Information("===================================================");
    Log.Information(" API running  → http://localhost:5000");
    Log.Information(" Swagger UI   → http://localhost:5000");
    Log.Information(" Health check → http://localhost:5000/health");
    Log.Information("===================================================");

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Application startup failed");
    throw;
}
finally
{
    Log.CloseAndFlush();
}