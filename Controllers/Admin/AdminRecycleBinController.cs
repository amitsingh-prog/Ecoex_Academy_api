using System.Text.Json;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using AcademyUser = Ecoeex_Academy_Api.Model.User;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>
    /// Deleted records: put them back, or remove them for good. Besides the Recycle Bin permission, the
    /// account needs the same permission on the record's module as for seeing and deleting it there.
    /// </summary>
    [ApiController]
    [Route("api/admin/recyclebin")]
    [Authorize(Roles = "Admin")]
    public class AdminRecycleBinController : ControllerBase
    {
        private static readonly Dictionary<string, (string Module, string Name)> Types = new()
        {
            [RecycleBin.Course] = ("courses", "Course"),
            [RecycleBin.User] = ("users", "User"),
            [RecycleBin.Session] = ("sessions", "Session"),
            [RecycleBin.BulkMail] = ("webinars", "BulkMail"),
            [RecycleBin.Role] = ("access", "Role"),
            [RecycleBin.KnowledgeCard] = ("knowledge", "Knowledge card"),
            [RecycleBin.KnowledgeSection] = ("knowledge", "Knowledge section")
        };

        private readonly AppDbContext _context;
        private readonly ActivityLogger _log;

        public AdminRecycleBinController(AppDbContext context, ActivityLogger log)
        {
            _context = context;
            _log = log;
        }

        private AdminAccess Me => HttpContext.Access();

        [Permit("recyclebin.view")]
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var items = await _context.tb_RecycleBin.AsNoTracking()
                .OrderByDescending(x => x.Id)
                .Select(x => new { x.Id, x.ItemType, x.Title, x.DeletedBy, x.DeletedAt })
                .ToListAsync();

            return Ok(items
                .Where(x => Types.TryGetValue(x.ItemType, out var type) && Me.Can($"{type.Module}.view"))
                .Select(x => new
                {
                    x.Id,
                    type = Types[x.ItemType].Name,
                    x.Title,
                    x.DeletedBy,
                    DeletedAt = DateTime.SpecifyKind(x.DeletedAt, DateTimeKind.Utc),
                    canChange = Me.Can($"{Types[x.ItemType].Module}.delete")
                }));
        }

        [Permit("recyclebin.edit")]
        [HttpPost("{id:int}/restore")]
        public async Task<IActionResult> Restore(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var (item, refused) = await FindAsync(id);
            if (item == null) return refused!;

            var name = $"{Types[item.ItemType].Name}: {item.Title}";
            try
            {
                if (item.ItemType is RecycleBin.KnowledgeCard or RecycleBin.KnowledgeSection)
                {
                    var problem = await RestoreKnowledgeAsync(item);
                    if (problem != null) return Conflict(new { message = problem });
                }
                else
                {
                    var rows = RecycleBin.Rows(_context, item);
                    var problem = await ProblemAsync(rows);
                    if (problem != null) return Conflict(new { message = problem });

                    // A course that has gone since cannot be pointed at again.
                    var interests = rows.OfType<UserInterestedCourse>().Select(i => i.CourseID).ToList();
                    var courses = await _context.tb_Courses.Where(c => interests.Contains(c.CourseID)).Select(c => c.CourseID).ToListAsync();
                    rows.RemoveAll(r => r is UserInterestedCourse interest && !courses.Contains(interest.CourseID));

                    await RecycleBin.RestoreAsync(_context, item.Id, rows);
                }
            }
            catch (DbUpdateException)
            {
                return Conflict(new { message = "This cannot be put back: it clashes with a record that exists now." });
            }

            await _log.WriteAsync("Restore", Types[item.ItemType].Module, true, name);
            return Ok(new { message = $"{name} is restored." });
        }

        [Permit("recyclebin.delete")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> DeleteForGood(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var (item, refused) = await FindAsync(id);
            if (item == null) return refused!;

            if (item.ItemType == RecycleBin.KnowledgeCard)
            {
                var sections = await _context.knowledge_master_details.Where(s => s.KnowledgeMasterId == item.ItemId).ToListAsync();
                var sectionIds = sections.Select(s => s.Id).ToList();
                _context.tb_RecycleBin.RemoveRange(await _context.tb_RecycleBin
                    .Where(x => x.ItemType == RecycleBin.KnowledgeSection && sectionIds.Contains(x.ItemId)).ToListAsync());
                _context.knowledge_master_details.RemoveRange(sections);
                _context.knowledge_master.RemoveRange(await _context.knowledge_master.Where(c => c.Id == item.ItemId && c.IsDeleted).ToListAsync());
            }
            else if (item.ItemType == RecycleBin.KnowledgeSection)
                _context.knowledge_master_details.RemoveRange(await _context.knowledge_master_details.Where(s => s.Id == item.ItemId && s.IsDeleted).ToListAsync());

            _context.tb_RecycleBin.Remove(item);
            await _context.SaveChangesAsync();

            var name = $"{Types[item.ItemType].Name}: {item.Title}";
            await _log.WriteAsync("Delete permanently", Types[item.ItemType].Module, true, name);
            return Ok(new { message = $"{name} is deleted permanently." });
        }

        private async Task<(RecycleBinItem? Item, IActionResult? Refused)> FindAsync(int id)
        {
            var item = await _context.tb_RecycleBin.FirstOrDefaultAsync(x => x.Id == id);
            if (item == null || !Types.TryGetValue(item.ItemType, out var type))
                return (null, NotFound(new { message = "This is no longer in the Recycle Bin." }));
            if (!Me.Can($"{type.Module}.delete"))
                return (null, PermissionFilter.Refused());
            return (item, null);
        }

        /// <summary>Why the rows cannot go back, or null.</summary>
        private async Task<string?> ProblemAsync(List<object> rows)
        {
            foreach (var row in rows)
            {
                switch (row)
                {
                    case Course course when await _context.tb_Courses.AnyAsync(c => c.CourseCode == course.CourseCode):
                        return $"Another course now uses the code {course.CourseCode}.";
                    case AcademyUser user:
                        if (await _context.tb_Users.AnyAsync(u => u.Email == user.Email))
                            return "A user with this email exists now.";
                        var mobile = AdminUserRules.MobileKey(user.Mobile);
                        if (mobile.Length > 0 && await _context.tb_Users.AnyAsync(u => u.Mobile != null && u.Mobile.Replace(" ", "").Replace("-", "").EndsWith(mobile)))
                            return "A user with this mobile number exists now.";
                        break;
                    case CourseSession session when !await _context.tb_Courses.AnyAsync(c => c.CourseID == session.CourseID):
                        return "The course of this session is deleted. Restore the course first.";
                    case Role role when await _context.tb_Roles.AnyAsync(r => r.Name == role.Name):
                        return $"A role named {role.Name} exists now.";
                    case RolePermission permission when !Me.Can($"{permission.Module}.{permission.Action}"):
                        return "This role has permissions that you do not have.";
                }
            }
            return null;
        }

        private async Task<string?> RestoreKnowledgeAsync(RecycleBinItem item)
        {
            if (item.ItemType == RecycleBin.KnowledgeSection)
            {
                var section = await _context.knowledge_master_details.FirstOrDefaultAsync(s => s.Id == item.ItemId);
                if (section == null) return "This section no longer exists.";
                if (await _context.knowledge_master.AnyAsync(c => c.Id == section.KnowledgeMasterId && c.IsDeleted))
                    return "The card of this section is deleted. Restore the card first.";
                (section.IsDeleted, section.UpdatedAt) = (false, DateTime.Now);
            }
            else
            {
                var card = await _context.knowledge_master.FirstOrDefaultAsync(c => c.Id == item.ItemId);
                if (card == null) return "This card no longer exists.";
                var title = card.Title.ToLower();
                if (await _context.knowledge_master.AnyAsync(c => c.Id != card.Id && !c.IsDeleted && (c.Slug == card.Slug || c.Title.ToLower() == title)))
                    return "Another card now has this title or address.";
                (card.IsDeleted, card.UpdatedAt) = (false, DateTime.Now);

                // Only the sections that went with the card come back; one deleted before stays in the bin.
                var ids = JsonSerializer.Deserialize<List<int>>(item.Data ?? "[]")!;
                foreach (var section in await _context.knowledge_master_details.Where(s => ids.Contains(s.Id)).ToListAsync())
                    (section.IsDeleted, section.UpdatedAt) = (false, DateTime.Now);
            }

            _context.tb_RecycleBin.Remove(item);
            await _context.SaveChangesAsync();
            return null;
        }
    }
}
