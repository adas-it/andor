using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Andor.Identity.RestApi.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IIdentityDbContext _db;
    private readonly IPasswordHasher<ApplicationUser> _hasher;

    public AuthController(IIdentityDbContext db, IPasswordHasher<ApplicationUser> hasher)
    {
        _db = db;
        _hasher = hasher;
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.UserName) || string.IsNullOrEmpty(dto.Password))
            return BadRequest();

        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await _db.Users.AnyAsync(user => user.UserName == dto.UserName, ct))
            return Conflict(new { error = "duplicate_username" });

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = dto.UserName
        };
        _ = user.AddMembership(IdentityGroups.Users, UserGroupSources.System, DateTime.UtcNow);

        user.PasswordHash = _hasher.HashPassword(user, dto.Password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Ok();
    }
}

public record RegisterDto(string UserName, string Password);