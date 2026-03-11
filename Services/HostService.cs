using Microsoft.EntityFrameworkCore;
using VisitorManagement.API.Data;
using VisitorManagement.API.DTOs;
using VisitorManagement.API.Helpers;
using VisitorManagement.API.Models;

using Host = VisitorManagement.API.Models.Host; 

namespace VisitorManagement.API.Services;

public interface IHostService
{
    Task<PagedResult<HostDto>> GetAllAsync(string? search, bool? isActive, int page, int pageSize);
    Task<HostDto?>             GetByIdAsync(Guid hostId);
    Task<HostDto>              CreateAsync(CreateHostRequest req, string actorId);
    Task<HostDto>              UpdateAsync(Guid hostId, UpdateHostRequest req, string actorId);
    Task                       DeactivateAsync(Guid hostId);
    Task                       ReactivateAsync(Guid hostId);
}

public class HostService : IHostService
{
    private readonly AppDbContext _db;

    public HostService(AppDbContext db) => _db = db;

    public async Task<PagedResult<HostDto>> GetAllAsync(
        string? search, bool? isActive, int page, int pageSize)
    {
        var q = _db.Hosts.AsNoTracking().AsQueryable();

        if (isActive.HasValue) q = q.Where(h => h.IsActive == isActive.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(h =>
                h.Name.ToLower().Contains(s) ||
                h.Email.ToLower().Contains(s) ||
                h.Department.ToLower().Contains(s));
        }

        q = q.OrderBy(h => h.Name);
        var total = await q.CountAsync();
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

        // Get visitor counts in one query
        var hostIds = items.Select(h => h.HostId).ToList();
        var counts  = await _db.VisitorEntries
            .Where(v => hostIds.Contains(v.HostId))
            .GroupBy(v => v.HostId)
            .Select(g => new { HostId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.HostId, x => x.Count);

        var dtos = items.Select(h => MappingHelper.ToDto(h, counts.GetValueOrDefault(h.HostId))).ToList();

        return new PagedResult<HostDto>(dtos, total, page, pageSize,
            (int)Math.Ceiling((double)total / pageSize));
    }

    public async Task<HostDto?> GetByIdAsync(Guid hostId)
    {
        var host = await _db.Hosts.AsNoTracking()
            .FirstOrDefaultAsync(h => h.HostId == hostId);
        if (host is null) return null;

        var count = await _db.VisitorEntries.CountAsync(v => v.HostId == hostId);
        return MappingHelper.ToDto(host, count);
    }

    public async Task<HostDto> CreateAsync(CreateHostRequest req, string actorId)
    {
        var email = req.Email.Trim().ToLower();
        if (await _db.Hosts.AnyAsync(h => h.Email == email))
            throw new InvalidOperationException("A host with this email already exists.");

        var host = new Host
        {
            Name       = req.Name.Trim(),
            Email      = email,
            Phone      = req.Phone?.Trim(),
            Department = req.Department.Trim(),
            IsActive   = true,
            CreatedBy  = actorId,
        };

        _db.Hosts.Add(host);
        await _db.SaveChangesAsync();
        return MappingHelper.ToDto(host, 0);
    }

    public async Task<HostDto> UpdateAsync(Guid hostId, UpdateHostRequest req, string actorId)
    {
        var host = await _db.Hosts.FindAsync(hostId)
            ?? throw new KeyNotFoundException("Host not found.");

        if (req.Name       is not null) host.Name       = req.Name.Trim();
        if (req.Email      is not null) host.Email      = req.Email.Trim().ToLower();
        if (req.Phone      is not null) host.Phone      = req.Phone.Trim();
        if (req.Department is not null) host.Department = req.Department.Trim();

        host.ModifiedAt = DateTime.UtcNow;
        host.ModifiedBy = actorId;
        await _db.SaveChangesAsync();

        var count = await _db.VisitorEntries.CountAsync(v => v.HostId == hostId);
        return MappingHelper.ToDto(host, count);
    }

    public async Task DeactivateAsync(Guid hostId)
    {
        var host = await _db.Hosts.FindAsync(hostId)
            ?? throw new KeyNotFoundException("Host not found.");
        host.IsActive  = false;
        host.ModifiedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task ReactivateAsync(Guid hostId)
    {
        var host = await _db.Hosts.FindAsync(hostId)
            ?? throw new KeyNotFoundException("Host not found.");
        host.IsActive  = true;
        host.ModifiedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }
}