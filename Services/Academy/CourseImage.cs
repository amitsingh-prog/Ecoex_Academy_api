using Ecoeex_Academy_Api.Services;

namespace Ecoex_Academy_Api.Services.Academy
{
    public static class CourseImage
    {
        /// <summary>
        /// Pictures uploaded from Admin are stored as a path on this API, so the user site needs the full address.
        /// Any other value (a web link, or a picture of the user site) is returned as it is.
        /// </summary>
        public static string? Url(string apiOrigin, string? value) =>
            value != null && value.StartsWith(KnowledgeContent.UploadPath) ? apiOrigin + value : value;
    }
}
