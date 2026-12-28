namespace Ecoeex_Academy_Api.Model
{
    // Tables from db/rbac.sql.

    public class Role
    {
        public int RoleId { get; set; }
        public string Name { get; set; } = null!;
        public bool IsSystem { get; set; }
    }

    public class RolePermission
    {
        public int RoleId { get; set; }
        public string Module { get; set; } = null!;
        public string Action { get; set; } = null!;
    }

    public class UserPermission
    {
        public int AdminUserId { get; set; }
        public string Module { get; set; } = null!;
        public string Action { get; set; } = null!;
        public bool IsAllowed { get; set; }
    }
}
