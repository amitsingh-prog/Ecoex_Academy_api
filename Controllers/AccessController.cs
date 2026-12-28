using Ecoex_Academy_Api.Services.Activity;
using System.Net.Mail;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers
{
    /// <summary>
    /// Admin accounts, roles and permissions.
    /// The Super Admin may change anything. Anyone else needs the "access" permissions, may not touch a
    /// Super Admin, their own account or their own role, and may only give or take away what they hold.
    /// </summary>
    [ApiController]
    [Route("api/access")]
    [Authorize(Roles = "Admin")]
    public class AccessController : ControllerBase
    {
        private const int MinimumPassword = 8;

        private readonly AppDbContext _context;

        private readonly ActivityLogger _activity;

        public AccessController(AppDbContext context,
            ActivityLogger activity)
        {
            _context = context;
            _activity = activity;
        }

        public record NewAccountRequest(string? Email, string? Password, int RoleId);
        public record AccountRequest(int RoleId, bool IsActive);
        public record PasswordRequest(string? Password);
        public record Override(string Permission, bool Allowed);
        public record OverridesRequest(List<Override>? Overrides);
        public record NewRoleRequest(string? Name);
        public record RolePermissionsRequest(List<string>? Permissions);

        private AdminAccess Me => HttpContext.Access();

        [HttpGet("me")]
        [AnyAdmin]
        public async Task<IActionResult> MyAccess() => Ok(new
        {
            userId = Me.AdminUserId,
            email = Me.Email,
            // No name is stored for an admin. If the same email is a registered user, that user's name is shown.
            name = await _context.tb_Users.AsNoTracking().Where(u => u.Email == Me.Email).Select(u => u.Name).FirstOrDefaultAsync(),
            role = Me.RoleName,
            isSuperAdmin = Me.IsSuperAdmin,
            permissions = Me.Permissions.Order()
        });

        [HttpGet("overview")]
        [Permit("access.view")]
        public async Task<IActionResult> Overview()
        {
            var roles = await _context.tb_Roles.AsNoTracking().OrderByDescending(r => r.IsSystem).ThenBy(r => r.RoleId).ToListAsync();
            var rolePermissions = await _context.tb_RolePermissions.AsNoTracking().ToListAsync();
            var overrides = await _context.tb_UserPermissions.AsNoTracking().ToListAsync();
            var accounts = await _context.tb_AdminUsers.AsNoTracking()
                .OrderBy(a => a.AdminUserId)
                .Select(a => new { a.AdminUserId, a.Email, a.RoleId, a.IsActive, a.CreatedAt })
                .ToListAsync();

            var superRole = roles.FirstOrDefault(r => r.Name == Permissions.SuperAdminRole)?.RoleId;

            return Ok(new
            {
                modules = Permissions.Modules.Select(m => new { key = m.Key, name = m.Name, actions = m.Actions }),
                roles = roles.Select(r => new
                {
                    roleId = r.RoleId,
                    name = r.Name,
                    isSystem = r.IsSystem,
                    isSuperAdmin = r.RoleId == superRole,
                    accounts = accounts.Count(a => a.RoleId == r.RoleId),
                    permissions = r.RoleId == superRole
                        ? Permissions.All.Order().ToList()
                        : rolePermissions.Where(p => p.RoleId == r.RoleId).Select(p => $"{p.Module}.{p.Action}").Order().ToList(),
                    canEdit = r.RoleId != superRole && (Me.IsSuperAdmin || r.RoleId != Me.RoleId)
                }),
                accounts = accounts.Select(a => new
                {
                    userId = a.AdminUserId,
                    email = a.Email,
                    roleId = a.RoleId,
                    isActive = a.IsActive,
                    createdAt = DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc),
                    isSuperAdmin = a.RoleId == superRole && superRole != null,
                    isSelf = a.AdminUserId == Me.AdminUserId,
                    canEdit = Me.IsSuperAdmin || (a.AdminUserId != Me.AdminUserId && a.RoleId != superRole),
                    overrides = overrides.Where(o => o.AdminUserId == a.AdminUserId)
                        .Select(o => new { permission = $"{o.Module}.{o.Action}", allowed = o.IsAllowed })
                })
            });
        }

        // ------------------------------------------------------------
        // Accounts
        // ------------------------------------------------------------

        [HttpPost("accounts")]
        [Permit("access.add")]
        public async Task<IActionResult> CreateAccount(NewAccountRequest request)
        {
            var email = (request.Email ?? "").Trim();
            if (email.Length > 150 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
                return Invalid("Please enter a valid email.");
            if ((request.Password ?? "").Length < MinimumPassword)
                return Invalid($"The password needs at least {MinimumPassword} characters.");

            using var hold = await AdminSaveLock.EnterAsync();

            var role = await _context.tb_Roles.FindAsync(request.RoleId);
            if (role == null) return Invalid("Please choose a role.");
            var refused = await MayGiveRoleAsync(role);
            if (refused != null) return refused;

            if (await _context.tb_AdminUsers.AnyAsync(a => a.Email == email))
                return Conflict(new { message = "This email already has an account." });

            var account = new AdminUser { Email = email, CreatedAt = DateTime.UtcNow, RoleId = role.RoleId, IsActive = true };
            account.PasswordHash = new PasswordHasher<AdminUser>().HashPassword(account, request.Password!);
            _context.tb_AdminUsers.Add(account);
            await _context.SaveChangesAsync();

            return Ok(new { userId = account.AdminUserId, message = "Account added." });
        }

        /// <summary>Changes an account's role, or switches it on or off.</summary>
        [HttpPut("accounts/{id:int}")]
        [Permit("access.edit")]
        public async Task<IActionResult> UpdateAccount(int id, AccountRequest request)
        {
            using var hold = await AdminSaveLock.EnterAsync();

            var account = await _context.tb_AdminUsers.FindAsync(id);
            if (account == null) return NotFound(new { message = "Account not found." });

            var role = await _context.tb_Roles.FindAsync(request.RoleId);
            if (role == null) return Invalid("Please choose a role.");

            var refused = await MayChangeAccountAsync(account);
            if (refused != null) return refused;

            if (!Me.IsSuperAdmin)
            {
                // Changing the role or switching off takes permissions away, so all of them must be held.
                var current = await EffectiveAsync(account);
                if (!current.All(Me.Can))
                    return PermissionFilter.Refused("This account has permissions that you do not have.");
                if (role.RoleId != account.RoleId)
                {
                    refused = await MayGiveRoleAsync(role);
                    if (refused != null) return refused;
                }
            }

            var superRole = await SuperRoleIdAsync();
            var stopsBeingSuper = account.RoleId == superRole && (role.RoleId != superRole || !request.IsActive);
            if (stopsBeingSuper &&
                !await _context.tb_AdminUsers.AnyAsync(a => a.AdminUserId != id && a.RoleId == superRole && a.IsActive))
                return Invalid("This is the only active Super Admin. Add another one first.");

            account.RoleId = role.RoleId;
            account.IsActive = request.IsActive;
            if (!request.IsActive)
            {
                // Signs the account out: it cannot renew its token.
                account.RefreshToken = null;
                account.RefreshTokenExpiry = null;
            }
            await _context.SaveChangesAsync();

            return Ok(new { message = "Saved." });
        }

        /// <summary>
        /// Sets a new password for an account. Passwords are stored only as a hash, so an existing password
        /// can never be shown; this is the way to give someone access again. The password is never logged.
        /// </summary>
        [HttpPut("accounts/{id:int}/password")]
        [Permit("access.edit")]
        public async Task<IActionResult> ResetPassword(int id, PasswordRequest request)
        {
            var password = request.Password ?? "";
            if (password.Length < MinimumPassword)
                return Invalid($"The password needs at least {MinimumPassword} characters.");
            if (password.Length > 100)
                return Invalid("The password can have at most 100 characters.");

            using var hold = await AdminSaveLock.EnterAsync();

            var account = await _context.tb_AdminUsers.FindAsync(id);
            if (account == null) return NotFound(new { message = "Account not found." });

            var refused = await MayChangeAccountAsync(account);
            if (refused != null) return refused;

            // Whoever knows the password can sign in as the account, so it may not hold more than the person resetting.
            if (!Me.IsSuperAdmin && !(await EffectiveAsync(account)).All(Me.Can))
                return PermissionFilter.Refused("This account has permissions that you do not have.");

            account.PasswordHash = new PasswordHasher<AdminUser>().HashPassword(account, password);
            if (account.AdminUserId != Me.AdminUserId)
            {
                // Signs the account out everywhere: its old token cannot be renewed.
                account.RefreshToken = null;
                account.RefreshTokenExpiry = null;
            }
            await _context.SaveChangesAsync();

            var entry = _activity.New("Password reset", "access", true, $"Admin account: {account.Email}");
            entry.RecordType = "Admin account";
            entry.RecordId = id.ToString();
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync(entry);

            return Ok(new { message = "Password changed." });
        }

        /// <summary>Replaces what is allowed or refused for one account on top of its role.</summary>
        [HttpPut("accounts/{id:int}/permissions")]
        [Permit("access.edit")]
        public async Task<IActionResult> SetOverrides(int id, OverridesRequest request)
        {
            var wanted = new Dictionary<string, bool>();
            foreach (var item in request.Overrides ?? new())
            {
                if (item?.Permission == null || !Permissions.All.Contains(item.Permission))
                    return Invalid("Unknown permission.");
                wanted[item.Permission] = item.Allowed;
            }

            using var hold = await AdminSaveLock.EnterAsync();

            var account = await _context.tb_AdminUsers.FindAsync(id);
            if (account == null) return NotFound(new { message = "Account not found." });

            var refused = await MayChangeAccountAsync(account);
            if (refused != null) return refused;
            if (account.RoleId == await SuperRoleIdAsync())
                return Invalid("A Super Admin always has every permission.");

            var existing = await _context.tb_UserPermissions.Where(p => p.AdminUserId == id).ToListAsync();
            var before = existing.ToDictionary(p => $"{p.Module}.{p.Action}", p => p.IsAllowed);

            var changed = before.Keys.Union(wanted.Keys)
                .Where(k => before.TryGetValue(k, out var a) != wanted.TryGetValue(k, out var b) || a != b);
            if (!changed.All(Me.Can))
                return PermissionFilter.Refused("You can only change permissions that you have.");

            foreach (var row in existing)
            {
                if (wanted.TryGetValue($"{row.Module}.{row.Action}", out var allowed)) row.IsAllowed = allowed;
                else _context.tb_UserPermissions.Remove(row);
            }
            foreach (var (permission, allowed) in wanted.Where(w => !before.ContainsKey(w.Key)))
            {
                var (module, action) = Permissions.Split(permission);
                _context.tb_UserPermissions.Add(new UserPermission { AdminUserId = id, Module = module, Action = action, IsAllowed = allowed });
            }
            await _context.SaveChangesAsync();

            await LogPermissionsAsync("Admin account", id, account.Email,
                before.ToDictionary(p => p.Key, p => (object?)(p.Value ? "allowed" : "refused")),
                wanted.ToDictionary(p => p.Key, p => (object?)(p.Value ? "allowed" : "refused")));

            return Ok(new { message = "Saved." });
        }

        // ------------------------------------------------------------
        // Roles
        // ------------------------------------------------------------

        [HttpPost("roles")]
        [Permit("access.add")]
        public async Task<IActionResult> CreateRole(NewRoleRequest request)
        {
            var name = (request.Name ?? "").Trim();
            if (name.Length is 0 or > 50) return Invalid("Enter a role name of up to 50 characters.");

            using var hold = await AdminSaveLock.EnterAsync();
            if (await _context.tb_Roles.AnyAsync(r => r.Name == name))
                return Conflict(new { message = "A role with this name already exists." });

            var role = new Role { Name = name };
            _context.tb_Roles.Add(role);
            await _context.SaveChangesAsync();

            return Ok(new { roleId = role.RoleId, message = "Role added." });
        }

        [HttpPut("roles/{id:int}/permissions")]
        [Permit("access.edit")]
        public async Task<IActionResult> SetRolePermissions(int id, RolePermissionsRequest request)
        {
            var wanted = (request.Permissions ?? new()).ToHashSet();
            if (!wanted.All(Permissions.All.Contains)) return Invalid("Unknown permission.");

            using var hold = await AdminSaveLock.EnterAsync();

            var role = await _context.tb_Roles.FindAsync(id);
            if (role == null) return NotFound(new { message = "Role not found." });
            if (role.Name == Permissions.SuperAdminRole) return Invalid("The Super Admin role cannot be changed.");
            if (!Me.IsSuperAdmin && id == Me.RoleId)
                return PermissionFilter.Refused("You cannot change your own role.");

            var existing = await _context.tb_RolePermissions.Where(p => p.RoleId == id).ToListAsync();
            var before = existing.Select(p => $"{p.Module}.{p.Action}").ToHashSet();

            var changed = new HashSet<string>(before);
            changed.SymmetricExceptWith(wanted);
            if (!changed.All(Me.Can))
                return PermissionFilter.Refused("You can only change permissions that you have.");

            _context.tb_RolePermissions.RemoveRange(existing.Where(p => !wanted.Contains($"{p.Module}.{p.Action}")));
            foreach (var permission in wanted.Where(w => !before.Contains(w)))
            {
                var (module, action) = Permissions.Split(permission);
                _context.tb_RolePermissions.Add(new RolePermission { RoleId = id, Module = module, Action = action });
            }
            await _context.SaveChangesAsync();

            await LogPermissionsAsync("Role", id, role.Name,
                before.Except(wanted).ToDictionary(p => p, _ => (object?)"allowed"),
                wanted.Except(before).ToDictionary(p => p, _ => (object?)"allowed"));

            return Ok(new { message = "Saved." });
        }

        [HttpDelete("roles/{id:int}")]
        [Permit("access.delete")]
        public async Task<IActionResult> DeleteRole(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();

            var role = await _context.tb_Roles.FindAsync(id);
            if (role == null) return NotFound(new { message = "Role not found." });
            if (role.IsSystem) return Invalid("This role cannot be deleted.");
            if (await _context.tb_AdminUsers.AnyAsync(a => a.RoleId == id))
                return Invalid("Accounts still use this role. Give them another role first.");

            var permissions = await _context.tb_RolePermissions.Where(p => p.RoleId == id).ToListAsync();
            if (!permissions.All(p => Me.Can($"{p.Module}.{p.Action}")))
                return PermissionFilter.Refused("This role has permissions that you do not have.");

            RecycleBin.Keep(_context, RecycleBin.Role, id, role.Name, Me.Email, new object[] { role }.Concat(permissions));
            _context.tb_RolePermissions.RemoveRange(permissions);
            _context.tb_Roles.Remove(role);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Role moved to the Recycle Bin." });
        }

        // ------------------------------------------------------------
        // Rules
        // ------------------------------------------------------------

        /// <summary>Old values are what was taken away or replaced, new values what was set.</summary>
        private async Task LogPermissionsAsync(string type, int id, string name,
            Dictionary<string, object?> before, Dictionary<string, object?> after)
        {
            var entry = _activity.New("Permission change", "access", true, $"{type}: {name}");
            entry.RecordType = type;
            entry.RecordId = id.ToString();
            entry.OldValues = ActivityLogger.Values(before);
            entry.NewValues = ActivityLogger.Values(after);
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync(entry);
        }

        private async Task<IActionResult?> MayChangeAccountAsync(AdminUser account)
        {
            if (Me.IsSuperAdmin) return null;
            if (account.AdminUserId == Me.AdminUserId) return PermissionFilter.Refused("You cannot change your own access.");
            if (account.RoleId == await SuperRoleIdAsync()) return PermissionFilter.Refused("You cannot change a Super Admin.");
            return null;
        }

        private async Task<IActionResult?> MayGiveRoleAsync(Role role)
        {
            if (Me.IsSuperAdmin) return null;
            if (role.Name == Permissions.SuperAdminRole) return PermissionFilter.Refused("Only a Super Admin can add a Super Admin.");

            var permissions = await _context.tb_RolePermissions.AsNoTracking().Where(p => p.RoleId == role.RoleId).ToListAsync();
            return permissions.All(p => Me.Can($"{p.Module}.{p.Action}"))
                ? null
                : PermissionFilter.Refused("This role has permissions that you do not have.");
        }

        private async Task<HashSet<string>> EffectiveAsync(AdminUser account)
        {
            if (account.RoleId == null) return new();
            var fromRole = await _context.tb_RolePermissions.AsNoTracking().Where(p => p.RoleId == account.RoleId).ToListAsync();
            var overrides = await _context.tb_UserPermissions.AsNoTracking().Where(p => p.AdminUserId == account.AdminUserId).ToListAsync();
            return AccessService.Effective(fromRole, overrides);
        }

        private Task<int?> SuperRoleIdAsync() =>
            _context.tb_Roles.Where(r => r.Name == Permissions.SuperAdminRole).Select(r => (int?)r.RoleId).FirstOrDefaultAsync();

        private BadRequestObjectResult Invalid(string message) => BadRequest(new { message });
    }
}
