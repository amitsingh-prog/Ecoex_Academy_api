using Hangfire.Client;
using Hangfire.Common;
using Hangfire.Server;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Services.Activity
{
    /// <summary>Notes what a reply says, for the entry written when the request ends.</summary>
    public sealed class ActivityResultFilter : IAlwaysRunResultFilter
    {
        public const string Failed = "activity.failed";
        public const string Message = "activity.message";

        public void OnResultExecuting(ResultExecutingContext context)
        {
            var value = context.Result switch
            {
                JsonResult json => json.Value,
                ObjectResult body => body.Value,
                _ => null
            };
            if (value == null) return;

            // Academy endpoints answer 200 with success = false when something is refused.
            var type = value.GetType();
            if ((type.GetProperty("success") ?? type.GetProperty("Success"))?.GetValue(value) is false)
                context.HttpContext.Items[Failed] = true;
            if ((type.GetProperty("message") ?? type.GetProperty("Message"))?.GetValue(value) is string message)
                context.HttpContext.Items[Message] = message;
        }

        public void OnResultExecuted(ResultExecutedContext context)
        {
        }
    }

    /// <summary>
    /// Records uploads, refused requests and failed changes. Successful changes are recorded with their
    /// values by <see cref="ActivityInterceptor"/>; sign-ins and approvals by their controllers.
    /// </summary>
    public sealed class ActivityMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ActivityLogger _log;

        public ActivityMiddleware(RequestDelegate next, ActivityLogger log)
        {
            _next = next;
            _log = log;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch
            {
                await RecordAsync(context, StatusCodes.Status500InternalServerError);
                throw;
            }

            await RecordAsync(context, context.Response.StatusCode);
        }

        private async Task RecordAsync(HttpContext context, int status)
        {
            var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
            if (action == null) return;

            var method = context.Request.Method;
            var changes = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
            var failed = status >= 400 || context.Items.ContainsKey(ActivityResultFilter.Failed);
            var message = context.Items[ActivityResultFilter.Message] as string;
            var module = Module(action.ControllerName);

            // Only a form that was already read: a refused request is not read again.
            var files = context.Features.Get<IFormFeature>() is { } feature && context.Request.HasFormContentType
                ? feature.Form?.Files
                : null;
            if (files is { Count: > 0 } && status is not (401 or 403))
            {
                var names = string.Join(", ", files.Select(f => $"{f.FileName} ({f.Length:N0} bytes)"));
                var check = context.Request.Query["dryRun"] == "true" ? " - checked only, nothing saved" : "";
                await _log.WriteAsync("Upload", module, !failed, $"{names}{check}{(failed && message != null ? ": " + message : "")}");
                if (failed) return;
            }

            if (context.Items.ContainsKey(ActivityLogger.Logged)) return;

            // 401 is mostly an expired token that the app renews, so it is not recorded here.
            string? name = null;
            if (status == StatusCodes.Status403Forbidden) name = "Refused";
            else if (status >= 500 || (changes && failed && status != StatusCodes.Status401Unauthorized)) name = "Failed";
            if (name == null) return;

            var entry = _log.New(name, module, false, $"{method} {context.Request.Path} ({status}){(message == null ? "" : ": " + message)}");
            entry.RecordId = context.Request.RouteValues.FirstOrDefault(v => v.Key.EndsWith("id", StringComparison.OrdinalIgnoreCase)).Value?.ToString();
            await _log.WriteAsync(entry);
        }

        private static string Module(string controller) => controller switch
        {
            "Auth" or "AcademyAuth" => "account",
            "User" or "AdminUsers" => "users",
            "AdminCourses" => "courses",
            "AdminPurchases" => "purchases",
            "Payment" => "payments",
            "AdminSessions" or "SessionParticipant" => "sessions",
            "AdminReminders" => "reminders",
            "AdminEmail" => "emailfooter",
            "Unsubscribe" => "email",
            "AcademyMember" or "AcademyCatalog" => "academy",
            _ => controller.ToLowerInvariant()
        };
    }

    /// <summary>Remembers who queued a background job, so its emails and changes are traced to them.</summary>
    public sealed class ActivityJobFilter : JobFilterAttribute, IClientFilter, IServerFilter
    {
        private const string Parameter = "ActivityActor";
        private readonly IHttpContextAccessor _http;

        private const string Address = "ActivityAddress";
        private readonly ActivityLogger _log;

        public ActivityJobFilter(IHttpContextAccessor http, ActivityLogger log) => (_http, _log) = (http, log);

        public void OnCreating(CreatingContext context)
        {
            // A job queued by another job keeps the first person.
            var who = _http.HttpContext?.User.FindFirstValue(ClaimTypes.Email) ?? ActivityLogger.ScheduledBy.Value;
            if (!string.IsNullOrEmpty(who)) context.SetJobParameter(Parameter, who);

            var from = _log.CurrentAddress();
            if (!string.IsNullOrEmpty(from)) context.SetJobParameter(Address, from);
        }

        public void OnCreated(CreatedContext context)
        {
        }

        public void OnPerforming(PerformingContext context)
        {
            ActivityLogger.ScheduledBy.Value = context.GetJobParameter<string>(Parameter);
            ActivityLogger.ScheduledFrom.Value = context.GetJobParameter<string>(Address);
        }

        public void OnPerformed(PerformedContext context)
        {
            ActivityLogger.ScheduledBy.Value = null;
            ActivityLogger.ScheduledFrom.Value = null;
        }
    }
}
