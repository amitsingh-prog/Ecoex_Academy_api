using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Admin;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.DTO;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Ecoeex_Academy_Api.Controllers
{
    // Admin endpoints of the Knowledge module. Deletes are soft deletes.
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/knowledge")]
    [Permit("knowledge.view")]
    public class KnowledgeController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly KnowledgeImageService _images;
        private readonly KnowledgeHtmlService _htmlFiles;

        public KnowledgeController(
            AppDbContext context,
            IConfiguration configuration,
            KnowledgeImageService images,
            KnowledgeHtmlService htmlFiles)
        {
            _context = context;
            _configuration = configuration;
            _images = images;
            _htmlFiles = htmlFiles;
        }

        private IActionResult Error(string message) => BadRequest(new { message });

        private IActionResult Missing(string what) => NotFound(new { message = $"{what} not found." });

        private IQueryable<KnowledgeMaster> Cards => _context.knowledge_master.Where(c => !c.IsDeleted);

        private IQueryable<KnowledgeDetail> Sections => _context.knowledge_master_details.Where(s => !s.IsDeleted);

        // ------------------------------------------------------------
        // Cards
        // ------------------------------------------------------------

        [HttpGet("cards")]
        public async Task<IActionResult> GetCards(int page = 1, int pageSize = 10, CancellationToken cancellationToken = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 50);

            var total = await Cards.CountAsync(cancellationToken);
            var rows = await Cards
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new
                {
                    c.Id,
                    c.Title,
                    c.Slug,
                    c.ShortDescription,
                    c.ImageUrl,
                    c.Status,
                    c.SortOrder,
                    c.PageJson,
                    SectionCount = _context.knowledge_master_details.Count(s => s.KnowledgeMasterId == c.Id && !s.IsDeleted)
                })
                .ToListAsync(cancellationToken);

            var items = rows.Select(c => new
            {
                c.Id,
                c.Title,
                c.Slug,
                c.ShortDescription,
                c.ImageUrl,
                c.Status,
                c.SortOrder,
                c.SectionCount,
                KnowledgeContent.ReadPage(c.PageJson).HtmlUrl
            });

            return Ok(new { total, page, pageSize, items });
        }

        // Lets the panel warn about a title before the card is saved.
        [HttpGet("cards/title-check")]
        public async Task<IActionResult> CheckTitle(string? title, int id = 0, CancellationToken cancellationToken = default) =>
            Ok(new { message = await TitleErrorAsync(CleanTitle(title), id, cancellationToken) });

        // One space between words, so that extra spaces cannot make a title look new.
        private static string? CleanTitle(string? title) =>
            KnowledgeContent.Text(title == null ? null : string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

        // Null when the title can be used. Capital letters do not make a title different.
        private async Task<string?> TitleErrorAsync(string? title, int cardId, CancellationToken cancellationToken)
        {
            if (title == null) return "Title is required.";
            var error = KnowledgeContent.TooLong(("Title", title, 200));
            if (error != null) return error;
            if (KnowledgeContent.Slugify(title).Length == 0) return "The title needs some English letters or numbers.";

            var lower = title.ToLower();
            return await Cards.AnyAsync(c => c.Id != cardId && c.Title.ToLower() == lower, cancellationToken)
                ? "Another card already has this title. Please use a different title."
                : null;
        }

        [HttpGet("cards/{id:int}")]
        public async Task<IActionResult> GetCard(int id, CancellationToken cancellationToken)
        {
            var card = await Cards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (card == null) return Missing("Card");

            var sections = await Sections.AsNoTracking()
                .Where(s => s.KnowledgeMasterId == id)
                .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);

            var page = KnowledgeContent.ReadPage(card.PageJson);

            return Ok(new
            {
                card.Id,
                card.Title,
                card.Slug,
                card.ShortDescription,
                card.ImageUrl,
                card.Status,
                page.HtmlUrl,
                page.Head,
                page.Foot,
                Sections = sections.Select(s => new
                {
                    s.Id,
                    s.MenuName,
                    s.CardText,
                    s.Label,
                    s.SectionTitle,
                    s.Description,
                    s.ImageUrl,
                    s.Status,
                    Blocks = KnowledgeContent.ReadBlocks(s.BlocksJson)
                })
            });
        }

        [Permit("knowledge.add")]
        [HttpPost("cards")]
        public async Task<IActionResult> CreateCard(KnowledgeCardRequest request, CancellationToken cancellationToken)
        {
            var card = new KnowledgeMaster { CreatedAt = DateTime.Now };
            var error = await ApplyCardAsync(card, request, cancellationToken);
            if (error != null) return Error(error);

            if (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId))
                card.CreatedBy = adminId;

            card.SortOrder = (await Cards.MaxAsync(c => (int?)c.SortOrder, cancellationToken) ?? 0) + 1;
            card.PageJson = KnowledgeContent.Write(new KnowledgePage
            {
                HtmlUrl = KnowledgeContent.Text(request.HtmlUrl),
                Head = new KnowledgePageHeader { Title = card.Title, Subtitle = card.ShortDescription, Stats = new() },
                Foot = new KnowledgePageFooter()
            });

            _context.knowledge_master.Add(card);
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { card.Id });
        }

        [Permit("knowledge.edit")]
        [HttpPut("cards/{id:int}")]
        public async Task<IActionResult> UpdateCard(int id, KnowledgeCardRequest request, CancellationToken cancellationToken)
        {
            var card = await Cards.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (card == null) return Missing("Card");

            var error = await ApplyCardAsync(card, request, cancellationToken);
            if (error != null) return Error(error);

            if (request.HtmlUrl != null)
            {
                var page = KnowledgeContent.ReadPage(card.PageJson);
                page.HtmlUrl = KnowledgeContent.Text(request.HtmlUrl);
                card.PageJson = KnowledgeContent.Write(page);
            }

            card.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { card.Id });
        }

        private async Task<string?> ApplyCardAsync(
            KnowledgeMaster card, KnowledgeCardRequest request, CancellationToken cancellationToken)
        {
            var title = CleanTitle(request.Title);
            var description = KnowledgeContent.Text(request.ShortDescription);
            var status = request.Status ?? card.Status;

            var error = await TitleErrorAsync(title, card.Id, cancellationToken)
                ?? KnowledgeContent.TooLong(("Short description", description, 500));
            if (error != null) return error;
            if (!KnowledgeStatus.IsValid(status)) return "Status must be active or inactive.";
            if (!KnowledgeContent.IsUploadedImage(request.ImageUrl)) return "Upload the card image first.";
            if (!KnowledgeHtmlService.IsUploadedFile(request.HtmlUrl)) return "Upload the HTML file first.";

            var requested = KnowledgeContent.Text(request.Slug);
            var slug = KnowledgeContent.Slugify(requested ?? title);
            if (slug.Length == 0) return "The web address needs some English letters or numbers.";
            // A renamed card keeps its address, so a new title may lead to an address already in use.
            var first = slug;
            for (var copy = 2; await Cards.AnyAsync(c => c.Slug == slug && c.Id != card.Id, cancellationToken); copy++)
            {
                if (requested != null) return "Another card already uses this web address.";
                slug = $"{first}-{copy}";
            }

            card.Title = title!;
            card.Slug = slug;
            card.ShortDescription = description;
            card.ImageUrl = KnowledgeContent.Text(request.ImageUrl);
            card.Status = status;
            return null;
        }

        [Permit("knowledge.edit")]
        [HttpPut("cards/{id:int}/page")]
        public async Task<IActionResult> UpdatePage(int id, KnowledgePage page, CancellationToken cancellationToken)
        {
            var card = await Cards.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (card == null) return Missing("Card");

            var error = KnowledgeContent.CheckPage(page);
            if (error != null) return Error(error);

            // Saving the header or footer must not drop the card's HTML file.
            page.HtmlUrl = KnowledgeContent.ReadPage(card.PageJson).HtmlUrl;
            card.PageJson = KnowledgeContent.Write(page);
            card.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { card.Id });
        }

        [Permit("knowledge.edit")]
        [HttpPut("cards/{id:int}/status")]
        public async Task<IActionResult> SetCardStatus(int id, KnowledgeStatusRequest request, CancellationToken cancellationToken)
        {
            if (!KnowledgeStatus.IsValid(request.Status)) return Error("Status must be active or inactive.");

            var card = await Cards.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (card == null) return Missing("Card");

            card.Status = request.Status!;
            card.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { card.Id, card.Status });
        }

        [Permit("knowledge.edit")]
        [HttpPut("cards/{id:int}/move")]
        public async Task<IActionResult> MoveCard(int id, KnowledgeMoveRequest request, CancellationToken cancellationToken)
        {
            var cards = await Cards.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync(cancellationToken);
            var index = cards.FindIndex(c => c.Id == id);
            if (index < 0) return Missing("Card");

            Move(cards, index, request.Direction);
            for (var i = 0; i < cards.Count; i++) cards[i].SortOrder = i + 1;

            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { id });
        }

        [Permit("knowledge.delete")]
        [HttpDelete("cards/{id:int}")]
        public async Task<IActionResult> DeleteCard(int id, CancellationToken cancellationToken)
        {
            var card = await Cards.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (card == null) return Missing("Card");

            card.IsDeleted = true;
            card.UpdatedAt = DateTime.Now;

            var sections = await Sections.Where(s => s.KnowledgeMasterId == id).ToListAsync(cancellationToken);
            RecycleBin.Add(_context, RecycleBin.KnowledgeCard, id, card.Title, HttpContext.Access().Email,
                System.Text.Json.JsonSerializer.Serialize(sections.Select(s => s.Id)));
            foreach (var section in sections)
            {
                section.IsDeleted = true;
                section.UpdatedAt = DateTime.Now;
            }

            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { id });
        }

        // ------------------------------------------------------------
        // Sections (knowledge_master_details)
        // ------------------------------------------------------------

        [Permit("knowledge.add")]
        [HttpPost("cards/{cardId:int}/sections")]
        public async Task<IActionResult> CreateSection(int cardId, KnowledgeSectionRequest request, CancellationToken cancellationToken)
        {
            if (!await Cards.AnyAsync(c => c.Id == cardId, cancellationToken)) return Missing("Card");

            var section = new KnowledgeDetail { KnowledgeMasterId = cardId, CreatedAt = DateTime.Now };
            var error = ApplySection(section, request);
            if (error != null) return Error(error);

            section.SortOrder = (await Sections
                .Where(s => s.KnowledgeMasterId == cardId)
                .MaxAsync(s => (int?)s.SortOrder, cancellationToken) ?? 0) + 1;

            _context.knowledge_master_details.Add(section);
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { section.Id });
        }

        [Permit("knowledge.edit")]
        [HttpPut("sections/{id:int}")]
        public async Task<IActionResult> UpdateSection(int id, KnowledgeSectionRequest request, CancellationToken cancellationToken)
        {
            var section = await Sections.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (section == null) return Missing("Section");

            var error = ApplySection(section, request);
            if (error != null) return Error(error);

            section.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { section.Id });
        }

        // A request without Blocks or Description keeps what is stored.
        private static string? ApplySection(KnowledgeDetail section, KnowledgeSectionRequest request)
        {
            var menu = KnowledgeContent.Text(request.MenuName);
            var title = KnowledgeContent.Text(request.SectionTitle);
            var cardText = KnowledgeContent.Text(request.CardText);
            var label = KnowledgeContent.Text(request.Label);

            if (menu == null || title == null) return "Menu name and heading are required.";
            var error = KnowledgeContent.TooLong(
                ("Menu name", menu, 60), ("Heading", title, 200), ("Chapter card text", cardText, 200),
                ("Small label", label, 200), ("Description", request.Description, 30000));
            if (error != null) return error;
            if (!KnowledgeContent.IsUploadedImage(request.ImageUrl)) return "Upload the section image first.";

            if (request.Blocks != null)
            {
                error = KnowledgeContent.PrepareBlocks(request.Blocks);
                if (error != null) return error;
                section.BlocksJson = KnowledgeContent.Write(request.Blocks);
            }

            section.MenuName = menu;
            section.SectionTitle = title;
            section.CardText = cardText;
            section.Label = label;
            if (request.Description != null) section.Description = KnowledgeContent.Clean(request.Description);
            section.ImageUrl = KnowledgeContent.Text(request.ImageUrl);
            return null;
        }

        [Permit("knowledge.edit")]
        [HttpPut("sections/{id:int}/status")]
        public async Task<IActionResult> SetSectionStatus(int id, KnowledgeStatusRequest request, CancellationToken cancellationToken)
        {
            if (!KnowledgeStatus.IsValid(request.Status)) return Error("Status must be active or inactive.");

            var section = await Sections.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (section == null) return Missing("Section");

            section.Status = request.Status!;
            section.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { section.Id, section.Status });
        }

        [Permit("knowledge.edit")]
        [HttpPut("sections/{id:int}/move")]
        public async Task<IActionResult> MoveSection(int id, KnowledgeMoveRequest request, CancellationToken cancellationToken)
        {
            var section = await Sections.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (section == null) return Missing("Section");

            var siblings = await Sections
                .Where(s => s.KnowledgeMasterId == section.KnowledgeMasterId)
                .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);

            Move(siblings, siblings.FindIndex(s => s.Id == id), request.Direction);
            for (var i = 0; i < siblings.Count; i++) siblings[i].SortOrder = i + 1;

            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { id });
        }

        [Permit("knowledge.delete")]
        [HttpDelete("sections/{id:int}")]
        public async Task<IActionResult> DeleteSection(int id, CancellationToken cancellationToken)
        {
            var section = await Sections.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (section == null) return Missing("Section");

            var cardTitle = await Cards.Where(c => c.Id == section.KnowledgeMasterId).Select(c => c.Title).FirstOrDefaultAsync(cancellationToken);
            RecycleBin.Add(_context, RecycleBin.KnowledgeSection, id, $"{section.MenuName} ({cardTitle})", HttpContext.Access().Email, null);
            section.IsDeleted = true;
            section.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { id });
        }

        private static void Move<T>(List<T> list, int index, int direction)
        {
            var target = index + Math.Sign(direction);
            if (target >= 0 && target < list.Count)
                (list[index], list[target]) = (list[target], list[index]);
        }

        // ------------------------------------------------------------
        // Site header settings
        // ------------------------------------------------------------

        [HttpGet("settings")]
        public async Task<IActionResult> GetSettings(CancellationToken cancellationToken)
        {
            var settings = await _context.knowledge_settings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
            return Ok(new
            {
                settings?.LogoUrl,
                settings?.HeaderTitle,
                settings?.HeaderDescription,
                settings?.HeaderImageUrl
            });
        }

        [Permit("knowledge.edit")]
        [HttpPut("settings")]
        public async Task<IActionResult> UpdateSettings(KnowledgeSettingsRequest request, CancellationToken cancellationToken)
        {
            var title = KnowledgeContent.Text(request.HeaderTitle);
            var description = KnowledgeContent.Text(request.HeaderDescription);

            if (title == null) return Error("Header title is required.");
            var error = KnowledgeContent.TooLong(("Header title", title, 200), ("Header description", description, 1000));
            if (error != null) return Error(error);
            if (!KnowledgeContent.IsUploadedImage(request.LogoUrl) || !KnowledgeContent.IsUploadedImage(request.HeaderImageUrl))
                return Error("Upload the image first.");

            var settings = await _context.knowledge_settings.FirstOrDefaultAsync(cancellationToken);
            if (settings == null)
            {
                settings = new KnowledgeSettings { Id = 1 };
                _context.knowledge_settings.Add(settings);
            }

            settings.LogoUrl = KnowledgeContent.Text(request.LogoUrl);
            settings.HeaderTitle = title;
            settings.HeaderDescription = description;
            settings.HeaderImageUrl = KnowledgeContent.Text(request.HeaderImageUrl);
            settings.UpdatedAt = DateTime.Now;

            await _context.SaveChangesAsync(cancellationToken);
            return Ok(new { message = "Saved." });
        }

        // ------------------------------------------------------------
        // Images and preview
        // ------------------------------------------------------------

        [Permit("knowledge.add", "knowledge.edit", "courses.add", "courses.edit")]
        [HttpPost("images")]
        [RequestSizeLimit(KnowledgeImageService.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> UploadImage(IFormFile? file, CancellationToken cancellationToken)
        {
            try
            {
                return Ok(new { url = await _images.SaveAsync(file, cancellationToken) });
            }
            catch (ArgumentException ex)
            {
                return Error(ex.Message);
            }
        }

        [Permit("knowledge.add", "knowledge.edit")]
        [HttpPost("html-files")]
        [RequestSizeLimit(KnowledgeHtmlService.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> UploadHtml(IFormFile? file, CancellationToken cancellationToken)
        {
            try
            {
                return Ok(new { url = await _htmlFiles.SaveAsync(file, cancellationToken) });
            }
            catch (ArgumentException ex)
            {
                return Error(ex.Message);
            }
        }

        // A short-lived token that lets the Academy site show inactive items.
        // It has its own audience, so it cannot be used as an admin login.
        [HttpPost("preview-token")]
        public IActionResult CreatePreviewToken()
        {
            var expiresAt = DateTime.UtcNow.AddMinutes(10);
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"]!));
            var token = new JwtSecurityToken(
                issuer: _configuration["Jwt:Issuer"],
                audience: PublicKnowledgeController.PreviewAudience,
                expires: expiresAt,
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

            return Ok(new { token = new JwtSecurityTokenHandler().WriteToken(token), expiresAt });
        }
    }
}
