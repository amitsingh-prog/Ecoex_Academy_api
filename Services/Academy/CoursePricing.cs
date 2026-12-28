namespace Ecoex_Academy_Api.Services.Academy
{
    /// <summary>The price rules used both by the Academy checkout and by Admin purchases.</summary>
    public static class CoursePricing
    {
        public const decimal GstPercent = 18;

        /// <summary>
        /// GST inside an order total. Checkout adds GST to the total without saving the amount,
        /// so it is worked back from the total when none is saved.
        /// </summary>
        public static decimal GstIn(decimal total, decimal savedGst) =>
            savedGst > 0 ? savedGst : total - total / (1 + GstPercent / 100);

        public static decimal EffectivePrice(decimal originalPrice)
        {
            if (originalPrice == 0)
                return 0;

            var today = DateTime.Today;
            var offerEndDate = new DateTime(2026, 8, 26);

            return today < offerEndDate ? 7000 : originalPrice;
        }

        public static bool IsSpaStudent(string? email) =>
            !string.IsNullOrWhiteSpace(email) &&
            email.Trim().EndsWith("@spa.ac.in", StringComparison.OrdinalIgnoreCase);

        /// <summary>Discount for one person buying these many courses together.</summary>
        public static decimal CourseDiscount(bool spaStudent, int courseCount)
        {
            if (spaStudent) return courseCount >= 1 ? 5500m * courseCount : 0;
            return courseCount >= 2 ? 2000m : 0;
        }
    }
}
