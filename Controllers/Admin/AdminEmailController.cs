using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Mailing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>The email footer settings, and uploading pictures for mails.</summary>
    [ApiController]
    [Route("api/admin/email")]
    [Authorize(Roles = "Admin")]
    public class AdminEmailController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly EmailImages _images;
        private readonly EmailFooterService _footers;

        public AdminEmailController(AppDbContext context, EmailImages images, EmailFooterService footers)
        {
            _context = context;
            _images = images;
            _footers = footers;
        }

        public sealed class FooterRequest
        {
            public string? ImagePath { get; set; }
            public int ImageWidth { get; set; } = 160;
            public string? FacebookUrl { get; set; }
            public string? InstagramUrl { get; set; }
            public string? LinkedInUrl { get; set; }
            public string? YouTubeUrl { get; set; }
            public string? CompanyName { get; set; }
            public string? Address { get; set; }
            public string? AddressLink { get; set; }
            public string? Note { get; set; }
        }

        [Permit("emailfooter.view")]
        [HttpGet("footer")]
        public async Task<IActionResult> Get()
        {
            var row = await _context.tb_EmailFooter.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1);
            var f = row ?? EmailFooter.Default();
            return Ok(new
            {
                saved = row != null,
                f.ImagePath,
                imageWidth = f.ImageWidth,
                f.FacebookUrl,
                f.InstagramUrl,
                f.LinkedInUrl,
                f.YouTubeUrl,
                companyName = f.CompanyName,
                address = f.Address,
                f.AddressLink,
                note = f.Note,
                baseUrl = _footers.BaseUrl(row?.BaseUrl)
            });
        }

        [Permit("emailfooter.view")]
        [HttpPost("footer/preview")]
        public async Task<IActionResult> Preview(FooterRequest request)
        {
            var saved = await _context.tb_EmailFooter.AsNoTracking().Select(x => x.BaseUrl).FirstOrDefaultAsync();
            var footer = Apply(new EmailFooter(), request);
            var html = EmailFooterHtml.Render(footer, _footers.BaseUrl(saved), "#");
            return Ok(new { html = $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body style=\"margin:0\">{html}</body></html>" });
        }

        [Permit("emailfooter.edit")]
        [HttpPut("footer")]
        public async Task<IActionResult> Save(FooterRequest request)
        {
            var error = Validate(request);
            if (error != null) return BadRequest(new { message = error });

            var footer = await _context.tb_EmailFooter.FirstOrDefaultAsync(x => x.Id == 1);
            if (footer == null) _context.tb_EmailFooter.Add(footer = new EmailFooter { Id = 1 });
            Apply(footer, request);
            footer.BaseUrl = _footers.RequestBaseUrl();
            footer.UpdatedBy = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Admin";
            footer.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return Ok(new { message = "Footer saved. It is now added to every email." });
        }

        [Permit("webinars.add", "webinars.edit", "emailfooter.edit")]
        [HttpPost("images")]
        [RequestSizeLimit(3 * 1024 * 1024)]
        public async Task<IActionResult> Upload(IFormFile? file)
        {
            var (path, error) = await _images.SaveAsync(file);
            if (error != null) return BadRequest(new { message = error });
            var saved = await _context.tb_EmailFooter.AsNoTracking().Select(x => x.BaseUrl).FirstOrDefaultAsync();
            return Ok(new { path, url = _footers.BaseUrl(saved) + path });
        }

        private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static EmailFooter Apply(EmailFooter footer, FooterRequest r)
        {
            footer.ImagePath = Trimmed(r.ImagePath);
            footer.ImageWidth = Math.Clamp(r.ImageWidth, 40, 560);
            footer.FacebookUrl = Trimmed(r.FacebookUrl);
            footer.InstagramUrl = Trimmed(r.InstagramUrl);
            footer.LinkedInUrl = Trimmed(r.LinkedInUrl);
            footer.YouTubeUrl = Trimmed(r.YouTubeUrl);
            footer.CompanyName = Trimmed(r.CompanyName) ?? "";
            footer.Address = Trimmed(r.Address) ?? "";
            footer.AddressLink = Trimmed(r.AddressLink);
            footer.Note = Trimmed(r.Note);
            return footer;
        }

        private string? Validate(FooterRequest r)
        {
            var name = Trimmed(r.CompanyName);
            var address = Trimmed(r.Address);
            if (name == null || name.Length > 200) return "Enter the company name (up to 200 characters).";
            if (address == null || address.Length > 300) return "Enter the company address (up to 300 characters).";
            if (Trimmed(r.Note) is { Length: > 500 }) return "The note can have up to 500 characters.";
            if (Trimmed(r.ImagePath) is { } image && !_images.Exists(image)) return "Upload the footer image again.";
            if (r.ImageWidth is < 40 or > 560) return "The image width must be 40 to 560 pixels.";

            foreach (var (label, url) in new[]
            {
                ("Facebook", r.FacebookUrl), ("Instagram", r.InstagramUrl), ("LinkedIn", r.LinkedInUrl),
                ("YouTube", r.YouTubeUrl), ("address", r.AddressLink)
            })
            {
                var link = Trimmed(url);
                if (link != null && (link.Length > 500 || link == "{ZoomLink}" || !EmailBlocks.IsLink(link)))
                    return $"Enter the full {label} link, starting with https://";
            }
            return null;
        }
    }
}
