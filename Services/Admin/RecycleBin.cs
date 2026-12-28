using System.Text.Json;
using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Model;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>Keeps deleted records so they can be put back.</summary>
    public static class RecycleBin
    {
        public const string Course = "Course";
        public const string User = "User";
        public const string Session = "Session";
        public const string BulkMail = "BulkMail";
        public const string Role = "Role";
        public const string KnowledgeCard = "KnowledgeCard";
        public const string KnowledgeSection = "KnowledgeSection";

        private sealed record Row(string Type, Dictionary<string, JsonElement> Values);

        /// <summary>
        /// Adds the bin entry. Call it just before removing the rows, so one save does both. The rows are
        /// given parents first: that is the order they are put back in.
        /// </summary>
        public static void Keep(AppDbContext context, string type, int id, string title, string? deletedBy, IEnumerable<object> rows)
        {
            var kept = rows.Select(row =>
            {
                var entry = context.Entry(row);
                return new Row(entry.Metadata.ClrType.Name, entry.Properties.ToDictionary(
                    p => p.Metadata.Name, p => JsonSerializer.SerializeToElement(p.CurrentValue, p.Metadata.ClrType)));
            }).ToList();
            Add(context, type, id, title, deletedBy, JsonSerializer.Serialize(kept));
        }

        public static void Add(AppDbContext context, string type, int id, string title, string? deletedBy, string? data) =>
            context.tb_RecycleBin.Add(new RecycleBinItem
            {
                ItemType = type,
                ItemId = id,
                Title = title.Length > 300 ? title[..300] : title,
                Data = data,
                DeletedBy = deletedBy,
                DeletedAt = DateTime.UtcNow
            });

        /// <summary>The rows kept with an entry, as new objects with their old numbers.</summary>
        public static List<object> Rows(AppDbContext context, RecycleBinItem item) =>
            JsonSerializer.Deserialize<List<Row>>(item.Data ?? "[]")!.Select(kept =>
            {
                var type = context.Model.GetEntityTypes().Single(t => t.ClrType.Name == kept.Type);
                var row = Activator.CreateInstance(type.ClrType)!;
                foreach (var property in type.GetProperties())
                    if (kept.Values.TryGetValue(property.Name, out var value))
                        property.PropertyInfo!.SetValue(row, value.Deserialize(property.ClrType));
                return row;
            }).ToList();

        /// <summary>Puts the rows back with their old numbers and removes the entry, all or nothing.</summary>
        public static Task RestoreAsync(AppDbContext context, int itemId, List<object> rows) =>
            context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                context.ChangeTracker.Clear();
                await using var transaction = await context.Database.BeginTransactionAsync();

                // One table at a time: SQL Server allows old numbers in only one table at once.
                foreach (var table in rows.GroupBy(r => r.GetType()))
                {
                    var type = context.Model.FindEntityType(table.Key)!;
                    var name = $"[{type.GetSchema() ?? "dbo"}].[{type.GetTableName()}]";
                    context.AddRange(table);
#pragma warning disable EF1002 // The table name comes from the model, never from a request.
                    await context.Database.ExecuteSqlRawAsync($"IF OBJECTPROPERTY(OBJECT_ID('{name}'), 'TableHasIdentity') = 1 SET IDENTITY_INSERT {name} ON");
                    await context.SaveChangesAsync();
                    await context.Database.ExecuteSqlRawAsync($"IF OBJECTPROPERTY(OBJECT_ID('{name}'), 'TableHasIdentity') = 1 SET IDENTITY_INSERT {name} OFF");
#pragma warning restore EF1002
                }

                await context.tb_RecycleBin.Where(x => x.Id == itemId).ExecuteDeleteAsync();
                await transaction.CommitAsync();
            });
    }
}
