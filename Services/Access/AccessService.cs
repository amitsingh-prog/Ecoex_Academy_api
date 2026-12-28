using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Services.Access
{
    /// <summary>What one signed-in admin may do, as the database says now.</summary>
    public sealed record AdminAccess(
        int AdminUserId, string Email, int? RoleId, string? RoleName, bool IsSuperAdmin, IReadOnlySet<string> Permissions)
    {
        public bool Can(string permission) => IsSuperAdmin || Permissions.Contains(permission);
    }

    public class AccessService
    {
        private readonly AppDbContext _context;

        public AccessService(AppDbContext context) => _context = context;

        /// <returns>Null when the account no longer exists or is switched off.</returns>
        public async Task<AdminAccess?> LoadAsync(int adminUserId, CancellationToken cancellationToken = default)
        {
            var account = await _context.tb_AdminUsers.AsNoTracking()
                .Where(a => a.AdminUserId == adminUserId)
                .Select(a => new
                {
                    a.Email,
                    a.IsActive,
                    a.RoleId,
                    Role = _context.tb_Roles.Where(r => r.RoleId == a.RoleId).Select(r => r.Name).FirstOrDefault()
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (account == null || !account.IsActive) return null;

            var isSuperAdmin = account.Role == Access.Permissions.SuperAdminRole;
            IReadOnlySet<string> permissions;

            // An account without a role has no access, whatever was set for it before.
            if (isSuperAdmin) permissions = Access.Permissions.All;
            else if (account.RoleId == null) permissions = new HashSet<string>();
            else
            {
                var fromRole = await _context.tb_RolePermissions.AsNoTracking()
                    .Where(p => p.RoleId == account.RoleId).ToListAsync(cancellationToken);
                var overrides = await _context.tb_UserPermissions.AsNoTracking()
                    .Where(p => p.AdminUserId == adminUserId).ToListAsync(cancellationToken);
                permissions = Effective(fromRole, overrides);
            }

            return new AdminAccess(adminUserId, account.Email, account.RoleId, account.Role, isSuperAdmin, permissions);
        }

        /// <summary>The role's permissions, plus those allowed for this account, minus those refused to it.</summary>
        public static HashSet<string> Effective(IEnumerable<RolePermission> fromRole, IEnumerable<UserPermission> overrides)
        {
            var result = fromRole.Select(p => $"{p.Module}.{p.Action}").ToHashSet();
            foreach (var item in overrides)
            {
                var permission = $"{item.Module}.{item.Action}";
                if (item.IsAllowed) result.Add(permission);
                else result.Remove(permission);
            }
            result.IntersectWith(Access.Permissions.All);
            return result;
        }
    }
}
