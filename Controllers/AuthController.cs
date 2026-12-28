using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Access;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using Microsoft.IdentityModel.Tokens;

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Ecoeex_Academy_Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IConfiguration _configuration;

        private readonly PasswordHasher<AdminUser> _passwordHasher;

        private readonly ActivityLogger _activity;

        public AuthController(
            AppDbContext context,
            IConfiguration configuration,
            ActivityLogger activity)
        {
            _activity = activity;
            _context = context;
            _configuration = configuration;

            _passwordHasher = new PasswordHasher<AdminUser>();
        }


        // =========================================================
        // REGISTER
        // =========================================================

        [HttpPost("register")]
        public async Task<IActionResult> Register(RegisterRequest request)
        {
            var existingUser = await _context.tb_AdminUsers
                .FirstOrDefaultAsync(x => x.Email == request.Email);

            if (existingUser != null)
            {
                return BadRequest(new
                {
                    message = "Admin already exists."
                });
            }

            var adminUser = new AdminUser
            {
                Email = request.Email,
                CreatedAt = DateTime.UtcNow,
                RoleId = await _context.tb_Roles
                    .Where(r => r.Name == Permissions.AdminRole)
                    .Select(r => (int?)r.RoleId)
                    .FirstOrDefaultAsync()
            };

            adminUser.PasswordHash =
                _passwordHasher.HashPassword(
                    adminUser,
                    request.Password);

            _context.tb_AdminUsers.Add(adminUser);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Admin registered successfully."
            });
        }


        // =========================================================
        // LOGIN
        // =========================================================

        [AllowAnonymous]
        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginRequest request)
        {
            var adminUser = await _context.tb_AdminUsers
                .FirstOrDefaultAsync(x =>
                    x.Email == request.Email);

            if (adminUser == null)
            {
                await LogSignInAsync(request.Email, null, false);
                return Unauthorized(new
                {
                    message = "Invalid email or password."
                });
            }

            var passwordResult =
                _passwordHasher.VerifyHashedPassword(
                    adminUser,
                    adminUser.PasswordHash,
                    request.Password);

            // A switched-off account gets the same answer as a wrong password.
            if (passwordResult ==
                PasswordVerificationResult.Failed || !adminUser.IsActive)
            {
                await LogSignInAsync(request.Email, adminUser, false);
                return Unauthorized(new
                {
                    message = "Invalid email or password."
                });
            }


            // Generate tokens

            var accessToken = GenerateAccessToken(adminUser);

            var refreshToken = GenerateRefreshToken();


            // Save refresh token

            adminUser.RefreshToken = refreshToken;

            adminUser.RefreshTokenExpiry =
                DateTime.UtcNow.AddDays(7);

            await _context.SaveChangesAsync();

            await LogSignInAsync(adminUser.Email, adminUser, true);

            return Ok(new
            {
                message = "Login successful.",

                accessToken = accessToken,

                refreshToken = refreshToken
            });
        }


        // =========================================================
        // LOGOUT
        // =========================================================

        // The browser forgets its tokens itself; this records that the admin signed out.
        [Authorize(Roles = "Admin")]
        [AnyAdmin]
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            await _activity.WriteAsync("Logout", "account");
            return Ok(new { message = "Logged out." });
        }


        private async Task LogSignInAsync(string? email, AdminUser? account, bool success)
        {
            var entry = _activity.New("Login", "account", success, success ? "Admin panel" : "Admin panel: wrong email or password");
            entry.ActorType = account == null ? "Anonymous" : "Staff";
            entry.ActorId = account?.AdminUserId;
            entry.ActorEmail = email;
            if (account?.RoleId != null)
                entry.RoleName = await _context.tb_Roles.Where(r => r.RoleId == account.RoleId).Select(r => r.Name).FirstOrDefaultAsync();
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync(entry);
        }


        // =========================================================
        // REFRESH TOKEN
        // =========================================================

        [AllowAnonymous]
        [HttpPost("refresh")]
        public async Task<IActionResult> Refresh(
            RefreshTokenRequest request)
        {
            var adminUser =
                await _context.tb_AdminUsers
                .FirstOrDefaultAsync(x =>
                    x.RefreshToken == request.RefreshToken);


            // Refresh token doesn't exist

            if (adminUser == null || !adminUser.IsActive)
            {
                return Unauthorized(new
                {
                    message = "Invalid refresh token."
                });
            }


            // Refresh token expired

            if (adminUser.RefreshTokenExpiry < DateTime.UtcNow)
            {
                return Unauthorized(new
                {
                    message = "Refresh token expired."
                });
            }


            // Generate new tokens

            var newAccessToken =
                GenerateAccessToken(adminUser);

            var newRefreshToken =
                GenerateRefreshToken();


            // Rotate refresh token

            adminUser.RefreshToken =
                newRefreshToken;

            adminUser.RefreshTokenExpiry =
                DateTime.UtcNow.AddDays(7);


            await _context.SaveChangesAsync();


            return Ok(new
            {
                accessToken = newAccessToken,

                refreshToken = newRefreshToken
            });
        }


        // =========================================================
        // ACCESS TOKEN
        // =========================================================

        private string GenerateAccessToken(
            AdminUser adminUser)
        {
            var claims = new List<Claim>
            {
                new Claim(
                    ClaimTypes.NameIdentifier,
                    adminUser.AdminUserId.ToString()),

                new Claim(
                    ClaimTypes.Email,
                    adminUser.Email),

                new Claim(
                    ClaimTypes.Role,
                    "Admin")
            };


            var key = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(
                    _configuration["Jwt:Key"]!));


            var credentials =
                new SigningCredentials(
                    key,
                    SecurityAlgorithms.HmacSha256);


            var token = new JwtSecurityToken(

                issuer:
                    _configuration["Jwt:Issuer"],

                audience:
                    _configuration["Jwt:Audience"],

                claims: claims,

                // Access token = 15 minutes
                expires:
                    DateTime.UtcNow.AddMinutes(15),

                signingCredentials:
                    credentials
            );


            return new JwtSecurityTokenHandler()
                .WriteToken(token);
        }


        // =========================================================
        // REFRESH TOKEN
        // =========================================================

        private string GenerateRefreshToken()
        {
            var randomBytes =
                RandomNumberGenerator.GetBytes(64);

            return Convert.ToBase64String(
                randomBytes);
        }
    }


    // =============================================================
    // REQUEST MODELS
    // =============================================================

    public class RegisterRequest
    {
        public string Email { get; set; } = null!;

        public string Password { get; set; } = null!;
    }


    public class LoginRequest
    {
        public string Email { get; set; } = null!;

        public string Password { get; set; } = null!;
    }


    public class RefreshTokenRequest
    {
        public string RefreshToken { get; set; } = null!;
    }
}