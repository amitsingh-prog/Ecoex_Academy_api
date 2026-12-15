using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Ecoeex_Academy_Api.Controllers
{
    // Read-only endpoints for the Academy site: active and not deleted, in sort order.
    // With a valid preview token inactive items are returned too.
    [ApiController]
    [AllowAnonymous]
    [Route("api/public/knowledge")]
    public class PublicKnowledgeController : ControllerBase
    {
        public const string PreviewAudience = "knowledge-preview";

        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;

        public PublicKnowledgeController(AppDbContext context, IConfiguration configuration)
        {
            _context = context;
            _configuration = configuration;
        }

        private bool IsPreview(string? token)
        {
            if (string.IsNullOrEmpty(token)) return false;
            try
            {
                new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
                {
                    ValidIssuer = _configuration["Jwt:Issuer"],
                    ValidAudience = PreviewAudience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"]!)),
                    ValidateIssuerSigningKey = true,
                    ClockSkew = TimeSpan.Zero
                }, out _);
                return true;
            }
            catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
            {
                return false;
            }
        }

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

        [HttpGet("cards")]
        public async Task<IActionResult> GetCards(
            int page = 1, int pageSize = 9, string? preview = null, CancellationToken cancellationToken = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 50);
            var isPreview = IsPreview(preview);

            var cards = _context.knowledge_master.AsNoTracking()
                .Where(c => !c.IsDeleted && (isPreview || c.Status == KnowledgeStatus.Active));

            var total = await cards.CountAsync(cancellationToken);
            var rows = await cards
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new { c.Title, c.Slug, c.ShortDescription, c.ImageUrl, c.Status, c.PageJson })
                .ToListAsync(cancellationToken);

            var items = rows.Select(c => new
            {
                c.Title,
                c.Slug,
                c.ShortDescription,
                c.ImageUrl,
                c.Status,
                KnowledgeContent.ReadPage(c.PageJson).HtmlUrl
            });

            return Ok(new { total, page, pageSize, preview = isPreview, items });
        }

        [HttpGet("cards/{slug}")]
        public async Task<IActionResult> GetCard(
            string slug, string? preview = null, CancellationToken cancellationToken = default)
        {
            var isPreview = IsPreview(preview);

            var card = await _context.knowledge_master.AsNoTracking().FirstOrDefaultAsync(
                c => c.Slug == slug && !c.IsDeleted && (isPreview || c.Status == KnowledgeStatus.Active),
                cancellationToken);
            if (card == null) return NotFound(new { message = "Page not found." });

            var sections = await _context.knowledge_master_details.AsNoTracking()
                .Where(s => s.KnowledgeMasterId == card.Id && !s.IsDeleted &&
                            (isPreview || s.Status == KnowledgeStatus.Active))
                .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);

            var page = KnowledgeContent.ReadPage(card.PageJson);

            return Ok(new
            {
                card.Title,
                card.Slug,
                card.ShortDescription,
                card.ImageUrl,
                card.Status,
                Preview = isPreview,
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
    }
}
