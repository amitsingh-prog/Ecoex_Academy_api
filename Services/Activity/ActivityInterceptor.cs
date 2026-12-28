using System.Data.Common;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ecoex_Academy_Api.Services.Activity
{
    /// <summary>
    /// Records every row the API adds, changes or deletes, with the old and new values.
    /// Nothing is recorded for a save that fails or a transaction that is rolled back.
    /// </summary>
    public sealed class ActivityInterceptor : SaveChangesInterceptor, IDbTransactionInterceptor
    {
        // Sign-in codes are never logged. Email bookkeeping is logged as the email itself,
        // and permission changes are logged as one entry by the Access screen.
        private static readonly HashSet<Type> Skipped = new()
        {
            typeof(ActivityLog), typeof(OtpRequest), typeof(EmailDispatch), typeof(SessionParticipant),
            typeof(tb_joining_reminder), typeof(RolePermission), typeof(UserPermission), typeof(WebinarRecipient),
            typeof(RecycleBinItem)
        };

        // Changed by every sign-in and token renewal.
        private static readonly HashSet<string> Ignored = new() { "PasswordHash", "RefreshToken", "RefreshTokenExpiry" };

        private sealed record Change(EntityEntry Entry, string Action, Dictionary<string, object?> Old, Dictionary<string, object?> New);

        private readonly ActivityLogger _log;
        private readonly List<Change> _saving = new();
        private readonly List<ActivityLog> _inTransaction = new();

        public ActivityInterceptor(ActivityLogger log) => _log = log;

        public override InterceptionResult<int> SavingChanges(DbContextEventData data, InterceptionResult<int> result)
        {
            Collect(data.Context);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData data, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Collect(data.Context);
            return ValueTask.FromResult(result);
        }

        public override int SavedChanges(SaveChangesCompletedEventData data, int result)
        {
            SavedAsync(data.Context).GetAwaiter().GetResult();
            return result;
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData data, int result, CancellationToken cancellationToken = default)
        {
            await SavedAsync(data.Context);
            return result;
        }

        public override void SaveChangesFailed(DbContextErrorEventData data) => _saving.Clear();

        public override Task SaveChangesFailedAsync(DbContextErrorEventData data, CancellationToken cancellationToken = default)
        {
            _saving.Clear();
            return Task.CompletedTask;
        }

        public ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection, TransactionEndEventData data, DbTransaction result, CancellationToken cancellationToken = default)
        {
            _inTransaction.Clear();
            return ValueTask.FromResult(result);
        }

        public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken cancellationToken = default) =>
            FlushAsync();

        public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData data) => FlushAsync().GetAwaiter().GetResult();

        public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken cancellationToken = default)
        {
            _inTransaction.Clear();
            return Task.CompletedTask;
        }

        public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData data) => _inTransaction.Clear();

        private Task FlushAsync()
        {
            var entries = _inTransaction.ToArray();
            _inTransaction.Clear();
            return _log.WriteAsync(entries);
        }

        private void Collect(DbContext? context)
        {
            _saving.Clear();
            if (context == null) return;

            context.ChangeTracker.DetectChanges();
            foreach (var entry in context.ChangeTracker.Entries())
            {
                if (Skipped.Contains(entry.Metadata.ClrType)) continue;

                var properties = entry.Properties.Where(p => !Ignored.Contains(p.Metadata.Name)).ToList();
                var old = new Dictionary<string, object?>();
                var now = new Dictionary<string, object?>();

                switch (entry.State)
                {
                    case EntityState.Added:
                        // Read after saving, when the database has given the row its number.
                        _saving.Add(new Change(entry, "Create", old, now));
                        break;

                    case EntityState.Deleted:
                        foreach (var p in properties) old[p.Metadata.Name] = p.OriginalValue;
                        _saving.Add(new Change(entry, "Delete", old, now));
                        break;

                    case EntityState.Modified:
                        foreach (var p in properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)))
                        {
                            old[p.Metadata.Name] = p.OriginalValue;
                            now[p.Metadata.Name] = p.CurrentValue;
                        }
                        if (now.Count > 0) _saving.Add(new Change(entry, "Update", old, now));
                        break;
                }
            }
        }

        private async Task SavedAsync(DbContext? context)
        {
            if (context == null || _saving.Count == 0) return;

            var entries = _saving.Select(ToEntry).ToArray();
            _saving.Clear();

            // Inside a transaction nothing is stored yet; the entries wait for the commit.
            if (context.Database.CurrentTransaction != null) _inTransaction.AddRange(entries);
            else await _log.WriteAsync(entries);
        }

        private ActivityLog ToEntry(Change change)
        {
            var type = change.Entry.Metadata.ClrType;
            if (change.Action == "Create")
                foreach (var p in change.Entry.Properties.Where(p => !Ignored.Contains(p.Metadata.Name)))
                    change.New[p.Metadata.Name] = p.CurrentValue;

            var entry = _log.New(change.Action, Module(type));
            entry.RecordType = type.Name.StartsWith("tb_") ? type.Name[3..] : type.Name;
            var key = change.Entry.Metadata.FindPrimaryKey();
            if (key != null)
                entry.RecordId = string.Join(",", key.Properties.Select(k => change.Entry.Property(k.Name).CurrentValue));
            entry.OldValues = ActivityLogger.Values(change.Old);
            entry.NewValues = ActivityLogger.Values(change.New);
            return entry;
        }

        private static string Module(Type type) => type.Name switch
        {
            "User" or "tb_userdetail" => "users",
            "Course" or "CourseDetail" or "PricingSetting" => "courses",
            "Order" or "OrderCourse" or "Enrollment" => "orders",
            "UserInterestedCourse" => "interests",
            "Payment" => "payments",
            "RegistrationGroup" or "RegistrationGroupMember" => "groups",
            "CourseSession" or "ZoomAccess" or "RecordingAccess" => "sessions",
            "ReminderSchedule" => "reminders",
            "Certificate" => "certificates",
            "Webinar" => "webinars",
            "EmailFooter" => "emailfooter",
            "EmailUnsubscribe" => "email",
            "KnowledgeSettings" or "KnowledgeMaster" or "KnowledgeDetail" => "knowledge",
            "tb_social_media_count" => "dashboard",
            "AdminUser" or "Role" => "access",
            _ => "other"
        };
    }
}
