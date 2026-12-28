using Ecoex_Academy_Api.Services.Activity;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services.Academy;
using Ecoex_Academy_Api.Services.Mailing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Controllers.Academy
{
    // Moved from the Academy site's page handlers. The JSON returned is unchanged.
    // No [ApiController]: the handlers give their own messages for missing values.
    [Route("api/academy/auth")]
    [AllowAnonymous]
    public class AcademyAuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IEmail_Services _es;
        private readonly StudentTokens _tokens;
        private readonly IGoogleIdentity _google;

        private readonly ActivityLogger _activity;
        private readonly MailQueue _queue;

        public AcademyAuthController(AppDbContext context, IEmail_Services es, StudentTokens tokens, IGoogleIdentity google,
            ActivityLogger activity, MailQueue queue)
        {
            _queue = queue;
            _activity = activity;
            _context = context;
            _es = es;
            _tokens = tokens;
            _google = google;
        }

        [HttpPost("register/send-otp")]
        public async Task<JsonResult> SendRegistrationOtp([FromBody] SendOtpModel model)
        {
            try
            {
                if (model == null || string.IsNullOrWhiteSpace(model.Email))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email is required."
                    });
                }


                // Check if user already exists
                var user = await _context.tb_Users
                    .FirstOrDefaultAsync(x => x.Email == model.Email);


                // Already registered
                if (user != null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email already registered. Please login.",
                        redirectUrl = "/Login"
                    });
                }


                // New user -> Send Registration OTP
                var result = await _queue.SendAsync(
                    job => job.Otp(model.Email, "Registration"),
                    () => _es.SendOtpAsync(model.Email, "Registration", "Email"),
                    "OTP sent successfully.");


                return new JsonResult(new
                {
                    success = result.Success,
                    message = result.Message
                });

            }
            catch (Exception ex)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = ex.Message
                });
            }
        }

        [HttpPost("register/verify-otp")]
        public async Task<JsonResult> VerifyRegistrationOtp([FromBody] VerifyOtpModel model)
        {
            try
            {
                if (model == null ||
                    string.IsNullOrWhiteSpace(model.Email) ||
                    string.IsNullOrWhiteSpace(model.Otp))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email and OTP are required."
                    });
                }

                var email = model.Email.Trim().ToLowerInvariant();

                // Verify OTP through your existing service
                var otpResult = await _es.VerifyOtpAsync(
                    email,
                    model.Otp,
                    "Registration"
                );

                if (!otpResult.Success)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = otpResult.Message
                    });
                }

                // Find the latest valid registration OTP
                var otpRequest = await _context.tb_OtpRequests
                    .Where(x =>
                        x.TargetType == "Email" &&
                        x.TargetValue == email &&
                        x.Purpose == "Registration" &&
                        x.ExpiresAt > DateTime.Now)
                    .OrderByDescending(x => x.CreatedAt)
                    .FirstOrDefaultAsync();

                if (otpRequest == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "OTP verification record not found."
                    });
                }

                // Server-side verification state
                otpRequest.VerifiedAt = DateTime.Now;

                await _context.SaveChangesAsync();

                return new JsonResult(new
                {
                    success = true,
                    message = "Email verified successfully."
                });
            }
            catch (Exception)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = "Unable to verify OTP."
                });
            }
        }

        [HttpPost("register")]
        public async Task<JsonResult> Register([FromBody] RegisterDto model)
        {
            try
            {
                if (model == null ||
                    string.IsNullOrWhiteSpace(model.Email) ||
                    string.IsNullOrWhiteSpace(model.Name))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid registration details."
                    });
                }

                var email = model.Email.Trim().ToLowerInvariant();

                // ==========================================
                // CHECK SERVER-SIDE OTP VERIFICATION
                // ==========================================

                var verifiedOtp = await _context.tb_OtpRequests
                    .Where(x =>
                        x.TargetType == "Email" &&
                        x.TargetValue == email &&
                        x.Purpose == "Registration" &&
                        x.VerifiedAt != null )
                    .OrderByDescending(x => x.VerifiedAt)
                    .FirstOrDefaultAsync();

                if (verifiedOtp == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Please verify your email before registering."
                    });
                }

                // ==========================================
                // CHECK EXISTING USER
                // ==========================================

                var user = await _context.tb_Users
                    .FirstOrDefaultAsync(x => x.Email == email);

                if (user != null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email already registered. Please login.",
                        redirectUrl = "/Login"
                    });
                }

                // ==========================================
                // CREATE USER
                // ==========================================

                user = new User
                {
                    Name = model.Name.Trim(),
                    Email = email,
                    Mobile = model.Mobile?.Trim() ?? "",
                    EmailVerified = true,
                    MobileVerified = false,
                    RegistrationType = "Individual",
                    UserType = "Primary",
                    AuthProvider = "Email",
                    CreatedAt = DateTime.Now
                };

                _context.tb_Users.Add(user);

                // Mark verification as consumed
                verifiedOtp.ConsumedAt = DateTime.Now;

                await _context.SaveChangesAsync();

                // ==========================================
                // SEND SUCCESS EMAIL
                // ==========================================

                await _queue.SendAsync(
                    job => job.Welcome(user.Email, user.Name),
                    () => _es.SendRegistrationSuccessEmailAsync(user.Email, user.Name),
                    "Registration email queued.");

                // ==========================================
                // LOGIN USER
                // ==========================================

                

                await LogSignInAsync(user.Email, user, "New registration");

                return new JsonResult(new
                {
                    success = true,
                    userId = user.UserId,
                    redirectUrl = "/Courses",
                    // Used by the Academy site to sign the user in; not passed to the browser.
                    auth = _tokens.For(user)
                });
            }
            catch (Exception)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = "Registration failed. Please try again."
                });
            }
        }

        [HttpPost("login/send-otp")]
        public async Task<JsonResult> SendLoginOtp([FromBody] SendOtpDto model)
        {
            try
            {
                if (model == null || string.IsNullOrWhiteSpace(model.Email))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email is required."
                    });
                }


                // Check registered user first
                var user = await _context.tb_Users
                    .FirstOrDefaultAsync(x => x.Email == model.Email);


                if (user == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email is not registered. Please register first.",
                        redirectUrl = "/Register"
                    });
                }


                // Send OTP only for registered user
                var result = await _queue.SendAsync(
                    job => job.Otp(model.Email, "Login"),
                    () => _es.SendOtpAsync(model.Email, "Login", "Email"),
                    "OTP sent successfully.");


                return new JsonResult(new
                {
                    success = result.Success,
                    message = result.Message
                });

            }
            catch (Exception ex)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = ex.Message
                });
            }
        }

        [HttpPost("login")]
        public async Task<JsonResult> Login([FromBody] LoginOtpDto model)
        {
            try
            {
                if (model == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid request."
                    });
                }

                if (string.IsNullOrWhiteSpace(model.Email))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Email is required."
                    });
                }

                if (string.IsNullOrWhiteSpace(model.Otp))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "OTP is required."
                    });
                }

                var otpResult = await _es.VerifyOtpAsync(
            model.Email,
            model.Otp,
            "Login"
        );

                if (!otpResult.Success)
                {
                    await LogSignInAsync(model.Email, null, "OTP: " + otpResult.Message);
                    return new JsonResult(new
                    {
                        success = false,
                        message = otpResult.Message
                    });
                }

                // Check User Exists
                var user = await _context.tb_Users
                    .FirstOrDefaultAsync(x => x.Email == model.Email);


                // User not registered
                if (user == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Your account is not registered. Please register first.",
                        redirectUrl = "/Register"
                    });
                }


                


                await LogSignInAsync(user.Email, user, "OTP");

                return new JsonResult(new
                {
                    success = true,
                    userId = user.UserId,
                    redirectUrl = "/Dashboard",
                    auth = _tokens.For(user)
                });

            }
            catch (Exception ex)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = ex.Message
                });
            }
        }

        // The Academy site does the Google redirect and passes Google's signed ID token here.
        [HttpPost("google")]
        public async Task<IActionResult> Google([FromBody] GoogleSignInModel model)
        {
            var person = await _google.VerifyAsync(model?.IdToken);

            if (person == null)
            {
                return new JsonResult(new { success = false, message = "Google authentication failed." });
            }

            if (string.IsNullOrWhiteSpace(person.Email))
            {
                return new JsonResult(new { success = false, message = "Email not received from Google." });
            }

            var user = await _context.tb_Users.FirstOrDefaultAsync(x => x.Email == person.Email);

            if (!model!.Register)
            {
                await LogSignInAsync(person.Email, user, user == null ? "Google: account not found" : "Google");
                return user == null
                    ? new JsonResult(new { success = false, notRegistered = true, message = "Account not found. Please register first." })
                    : new JsonResult(new { success = true, auth = _tokens.For(user) });
            }

            // Existing account on the register page: the user is sent to Login, not signed in.
            if (user != null)
            {
                return new JsonResult(new { success = true, isNewUser = false });
            }

            user = new User
            {
                Name = person.Name ?? "",
                Email = person.Email,
                Mobile = "",
                PasswordHash = null,
                AuthProvider = "Google",
                RegistrationType = "Individual",
                UserType = "Primary",
                EmailVerified = true,
                MobileVerified = false,
                CreatedAt = DateTime.Now
            };

            _context.tb_Users.Add(user);
            await _context.SaveChangesAsync();

            await LogSignInAsync(user.Email, user, "Google, new account");

            return new JsonResult(new { success = true, isNewUser = true, auth = _tokens.For(user) });
        }

        /// <summary>A sign-in succeeded when there is a user and the note is not a refusal.</summary>
        private async Task LogSignInAsync(string? email, User? user, string note)
        {
            var entry = _activity.New("Login", "account", user != null, "Academy site, " + note);
            entry.ActorType = user == null ? "Anonymous" : "Learner";
            entry.ActorId = user?.UserId;
            entry.ActorEmail = email;
            entry.RoleName = user == null ? null : "User";
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync(entry);
        }

        public class RegisterDto
        {
            public string Name { get; set; } = "";
            public string Email { get; set; } = "";
            public string Mobile { get; set; } = "";
        }

        public class SendOtpModel
        {
            public string Email { get; set; } = "";
        }

        public class VerifyOtpModel
        {
            public string Email { get; set; } = "";
            public string Otp { get; set; } = "";
        }

        public class SendOtpDto
        {
            public string Email { get; set; } = "";
        }

        public class LoginOtpDto
        {
            public string Email { get; set; } = "";
            public string Otp { get; set; } = "";
        }

        public class GoogleSignInModel
        {
            public string? IdToken { get; set; }
            public bool Register { get; set; }
        }
    }
}
