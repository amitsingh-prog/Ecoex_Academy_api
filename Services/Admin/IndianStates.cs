namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>The States and Union Territories offered on the Academy payment page.</summary>
    public static class IndianStates
    {
        public static readonly string[] All =
        {
            "Andhra Pradesh", "Arunachal Pradesh", "Assam", "Bihar", "Chhattisgarh", "Goa", "Gujarat", "Haryana",
            "Himachal Pradesh", "Jharkhand", "Karnataka", "Kerala", "Madhya Pradesh", "Maharashtra", "Manipur",
            "Meghalaya", "Mizoram", "Nagaland", "Odisha", "Punjab", "Rajasthan", "Sikkim", "Tamil Nadu", "Telangana",
            "Tripura", "Uttar Pradesh", "Uttarakhand", "West Bengal",
            "Andaman and Nicobar Islands", "Chandigarh", "Dadra and Nagar Haveli and Daman and Diu", "Delhi",
            "Jammu and Kashmir", "Ladakh", "Lakshadweep", "Puducherry"
        };

        /// <summary>The name as written in the list, whatever the capital letters; null when it is not in the list.</summary>
        public static string? Match(string? state) =>
            All.FirstOrDefault(s => string.Equals(s, (state ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
