namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>
    /// Lets one Admin save run at a time, so two requests cannot both pass an "is it already there?" check.
    /// It works within one running API. Several API servers would need a unique rule in the database.
    /// </summary>
    public static class AdminSaveLock
    {
        private static readonly SemaphoreSlim Gate = new(1, 1);

        public static async Task<IDisposable> EnterAsync()
        {
            await Gate.WaitAsync();
            return new Release();
        }

        private sealed class Release : IDisposable
        {
            public void Dispose() => Gate.Release();
        }
    }
}
