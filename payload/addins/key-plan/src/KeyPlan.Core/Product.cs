namespace KeyPlan.Core
{
    /// <summary>
    /// The product's name, contacts and user-facing texts, in one host-free place.
    /// build.sh reads the Name, SupportEmail, SupportUrl, PrivacyUrl, EulaUrl and MarketplaceAppId lines below into PackageContents,
    /// the .addin and the help page, so keep each on one line as <c>public const string X = "...";</c>.
    /// </summary>
    public static class Product
    {
        public const string Name = "Key Plan";
        public const string FullName = Name + " for Revit";
        public const string SupportEmail = "contact@brightsteptech.com";
        public const string SupportUrl = "https://brightsteptech.com/apps/key-plan-revit/support/";
        public const string PrivacyUrl = "https://brightsteptech.com/apps/key-plan-revit/privacy/";
        public const string EulaUrl = "https://brightsteptech.com/apps/key-plan-revit/eula/";
        /// <summary>Marketplace app id from the publisher portal. Empty = trial only, no network call. RELEASE=1 ./build.sh fails while empty.</summary>
        public const string MarketplaceAppId = "";
        public const string LicenseCheckFailed = "We couldn't check your license just now, so it runs as normal this time. If this keeps happening, write to " + SupportEmail + ".";
        /// <summary>Our listing page. PLACEHOLDER until Autodesk publishes the app.</summary>
        public const string StoreUrl = "";
        public const string StoreFallbackUrl = "https://marketplace.autodesk.com/";
        public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;

        public const string TabName = "Brightstep";
        public const string PanelName = "Key Plan";
        public const string RunButtonId = "BrightstepKeyPlanRun";
        public const string RemoveButtonId = "BrightstepKeyPlanRemove";
        public const string HelpButtonId = "BrightstepKeyPlanHelp";

        public const string AppDataFolder = "KeyPlan";
        public const string SigningSalt = "keyplan-2026-12";
        public const string VendorId = "BRST";
        public const string AddInId = "28d73e22-d19e-4a6c-a459-a311029c75d9";

        /// <summary>Extensible Storage marker on every element we make (key plan copies, fills, the run record). Remove deletes only these.</summary>
        public const string MarkSchemaGuid = "2e738426-8ddf-4204-aa87-d119c3d2f690";
        /// <summary>Our filled region type (made once, editable in Revit; Remove never deletes it).</summary>
        public const string FillTypeName = "Key Plan - Shown Area";
        public const string RunTransactionName = "Key Plan";

        /// <summary>
        /// H0 result per Revit year: which frame GetCropShape() uses. "" = unproven (both readings, Check unless they agree or the
        /// scope box decides). Set to "model" or "cropbox" only from a host run in that year, with the evidence path in PROGRESS.md.
        /// </summary>
        public static CropFrame CropFrameFor(int revitYear) => CropFrame.Unproven;

        public static string TrialEnded(string? licenseMessage) =>
            string.IsNullOrWhiteSpace(licenseMessage)
                ? "Your trial has ended. Buy " + Name + " on the Autodesk Marketplace to keep using it."
                : licenseMessage!;

        public static string AboutText(string version) =>
            FullName + " " + version + "\nBrightstep Tech Inc\n\nSupport: " + SupportEmail + "\n" + SupportUrl;
    }
}
