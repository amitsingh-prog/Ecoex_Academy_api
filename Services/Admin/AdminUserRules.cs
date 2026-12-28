using Ecoeex_Academy_Api.Model;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>Checks and values for a user added by an Admin. The saved values match self-registration.</summary>
    public static class AdminUserRules
    {
        public static string Email(string? email) => (email ?? "").Trim().ToLowerInvariant();

        public static string? Check(string? name, string? email, string? mobile, bool mobileRequired = false)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Name is required.";
            if (name.Trim().Length > 100) return "Name is too long (100 characters at most).";

            var address = Email(email);
            if (address.Length == 0) return "Email is required.";
            if (address.Length > 150 || !MailAddress.TryCreate(address, out var parsed) || parsed.Address != address || !parsed.Host.Contains('.'))
                return "Email is not valid.";

            return CheckMobile(mobile, mobileRequired);
        }

        /// <summary>A mobile number is exactly 10 digits. Spaces and dashes are ignored; +91 is not accepted.</summary>
        public static string? CheckMobile(string? mobile, bool required)
        {
            if (string.IsNullOrWhiteSpace(mobile)) return required ? "Mobile number is required." : null;
            return Regex.IsMatch(Digits(mobile), @"^[0-9]{10}$") ? null : "Mobile number must be exactly 10 digits.";
        }

        /// <summary>The number without spaces and dashes.</summary>
        public static string Digits(string? mobile) => (mobile ?? "").Replace(" ", "").Replace("-", "").Trim();

        /// <summary>The last 10 digits, so "+91 98765-43210" and "9876543210" count as the same number.</summary>
        public static string MobileKey(string? mobile)
        {
            var digits = new string((mobile ?? "").Where(char.IsDigit).ToArray());
            return digits.Length > 10 ? digits[^10..] : digits;
        }

        /// <summary>Values used on more than one row, with those row numbers as text.</summary>
        public static Dictionary<string, string> Repeated(IEnumerable<(int Row, string Key)> values) =>
            values.Where(v => v.Key.Length > 0)
                .GroupBy(v => v.Key)
                .Where(g => g.Count() > 1)
                .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(v => v.Row)));

        /// <summary>Same record the Academy sign-up creates, without the OTP step.</summary>
        public static User NewUser(string name, string email, string? mobile) => new()
        {
            Name = name.Trim(),
            Email = Email(email),
            Mobile = Digits(mobile),
            EmailVerified = true,
            MobileVerified = false,
            RegistrationType = "Individual",
            UserType = "Primary",
            AuthProvider = "Email",
            CreatedAt = DateTime.Now
        };
    }
}
