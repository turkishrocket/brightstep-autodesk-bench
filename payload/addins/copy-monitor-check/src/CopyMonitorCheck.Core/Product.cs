namespace CopyMonitorCheck.Core
{
    /// <summary>
    /// The product's name, contacts and user-facing texts, in one host-free place.
    /// build.sh reads the Name, SupportEmail, SupportUrl, PrivacyUrl, EulaUrl and MarketplaceAppId lines below,
    /// so keep each on one line as <c>public const string X = "...";</c>.
    /// </summary>
    public static class Product
    {
        public const string Name = "Copy Monitor Check";
        public const string FullName = Name + " for Revit";
        public const string Slug = "copy-monitor-check-revit";
        public const string SupportEmail = "contact@brightsteptech.com";
        public const string SupportUrl = "https://brightsteptech.com/apps/copy-monitor-check-revit/support/";
        public const string PrivacyUrl = "https://brightsteptech.com/apps/copy-monitor-check-revit/privacy/";
        public const string EulaUrl = "https://brightsteptech.com/apps/copy-monitor-check-revit/eula/";
        /// <summary>Marketplace app id from the publisher portal. Empty = trial only, no network call. RELEASE=1 ./build.sh fails while empty.</summary>
        public const string MarketplaceAppId = "";
        public const string LicenseCheckFailed = "We couldn't check your license just now, so it runs as normal this time. If this keeps happening, write to " + SupportEmail + ".";
        public const string StoreUrl = "";
        public const string StoreFallbackUrl = "https://marketplace.autodesk.com/";
        public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;

        public const string TabName = "Brightstep";
        public const string PanelName = "Copy Monitor";
        public const string RunButtonId = "BrightstepCopyMonitorCheckRun";
        public const string HelpButtonId = "BrightstepCopyMonitorCheckHelp";
        public const string RunCommandName = "Check Copy/Monitor";

        public const string AppDataFolder = "CopyMonitorCheck";
        public const string SigningSalt = "cmc-2026-12";
        public const string VendorId = "BRST";
        public const string AddInId = "0ebe5069-41f2-4623-b373-80d310eb421f";

        /// <summary>Extensible Storage schema CopyMonitorCheck.Run on one DataStorage element (written only when "Remember this run" is checked).</summary>
        public const string SchemaGuid = "b0a6928f-7461-4ca9-b3e2-6236174e87a4";
        public const string SchemaName = "CopyMonitorCheckRun";
        public const string TransactionRemember = "Copy Monitor Check: remember run";

        public static string TrialEnded(string? licenseMessage) =>
            string.IsNullOrWhiteSpace(licenseMessage)
                ? "Your trial has ended. Buy " + Name + " on the Autodesk Marketplace to keep using it. You can still see the result table; export and Remember this run stay off."
                : licenseMessage!;

        public static string AboutText(string version) =>
            FullName + " " + version + "\nBrightstep Tech Inc\n\nSupport: " + SupportEmail + "\n" + SupportUrl;
    }
}
