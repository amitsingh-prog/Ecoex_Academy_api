namespace Ecoex_Academy_Api.Services.Access
{
    public sealed record ModuleInfo(string Key, string Name, string[] Actions);

    /// <summary>Everything that can be permitted. A permission is written "module.action".</summary>
    public static class Permissions
    {
        public const string SuperAdminRole = "Super Admin";
        public const string AdminRole = "Admin";

        public static readonly IReadOnlyList<ModuleInfo> Modules = new ModuleInfo[]
        {
            new("dashboard", "Dashboard", new[] { "view", "add", "edit", "export" }),
            new("users", "Users", new[] { "view", "add", "edit", "delete", "export", "send" }),
            new("courses", "Courses", new[] { "view", "add", "edit", "delete" }),
            new("interests", "Interested Courses", new[] { "view", "export" }),
            new("purchases", "Purchases", new[] { "view", "add", "send" }),
            new("payments", "Payments", new[] { "view", "edit", "export" }),
            new("sessions", "Sessions", new[] { "view", "add", "edit", "delete", "send" }),
            new("reminders", "Reminders", new[] { "view", "delete", "send" }),
            new("certificates", "Certificates", new[] { "view", "send" }),
            new("webinars", "BulkMails", new[] { "view", "add", "edit", "delete", "export", "send" }),
            new("emailfooter", "Email footer", new[] { "view", "edit" }),
            new("knowledge", "Knowledge", new[] { "view", "add", "edit", "delete" }),
            new("recyclebin", "Recycle Bin", new[] { "view", "edit", "delete" }),
            new("access", "Access & Permissions", new[] { "view", "add", "edit", "delete" }),
            new("activity", "Activity Log", new[] { "view", "export" })
        };

        public static readonly IReadOnlySet<string> All =
            Modules.SelectMany(m => m.Actions.Select(a => $"{m.Key}.{a}")).ToHashSet();

        public static (string Module, string Action) Split(string permission)
        {
            var dot = permission.IndexOf('.');
            return (permission[..dot], permission[(dot + 1)..]);
        }
    }
}
