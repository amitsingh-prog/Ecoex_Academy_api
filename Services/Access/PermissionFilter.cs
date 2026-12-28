using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Ecoex_Academy_Api.Services.Access
{
    /// <summary>
    /// The admin endpoint needs one of these permissions. On a method it replaces the one on the class.
    /// An admin endpoint without this (or <see cref="AnyAdminAttribute"/>) is open to the Super Admin only.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class PermitAttribute : Attribute
    {
        public PermitAttribute(params string[] anyOf) => AnyOf = anyOf;
        public string[] AnyOf { get; }
    }

    /// <summary>Every signed-in admin may call this.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class AnyAdminAttribute : Attribute
    {
    }

    /// <summary>Checks every admin call against the database, so a change applies from the next request.</summary>
    public sealed class PermissionFilter : IAsyncAuthorizationFilter
    {
        private readonly AccessService _access;

        public PermissionFilter(AccessService access) => _access = access;

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            var metadata = context.ActionDescriptor.EndpointMetadata;
            var user = context.HttpContext.User;

            // Public endpoints and Academy users are handled by the sign-in rules, not by this.
            if (metadata.OfType<IAllowAnonymous>().Any() || !user.IsInRole("Admin") || context.Result != null) return;

            var account = int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? await _access.LoadAsync(id, context.HttpContext.RequestAborted)
                : null;

            if (account == null)
            {
                context.Result = new UnauthorizedObjectResult(new { message = "This account can no longer sign in." });
                return;
            }

            context.HttpContext.Items[typeof(AdminAccess)] = account;

            if (account.IsSuperAdmin || metadata.OfType<AnyAdminAttribute>().Any()) return;

            var permit = metadata.OfType<PermitAttribute>().LastOrDefault();
            if (permit == null || !permit.AnyOf.Any(account.Can))
                context.Result = Refused();
        }

        public static ObjectResult Refused(string message = "You do not have permission to do this.") =>
            new(new { message }) { StatusCode = StatusCodes.Status403Forbidden };
    }

    public static class AccessExtensions
    {
        /// <summary>The account the filter loaded for this request.</summary>
        public static AdminAccess Access(this HttpContext context) => (AdminAccess)context.Items[typeof(AdminAccess)]!;
    }
}
