namespace DeedPlotter.Core
{
    /// <summary>Name, ids, contacts and user-facing texts. build.sh reads the const string lines below.</summary>
    public static class Product
    {
        public const string Name = "Deed Plotter for AutoCAD";
        /// <summary>Folder, record-store and AppName id. Never change it after release (the trial record is keyed on it).</summary>
        public const string Id = "DeedPlotter";
        public const string SupportEmail = "contact@brightsteptech.com";
        public const string SupportUrl = "https://brightsteptech.com/apps/deed-plotter/support/";
        public const string PrivacyUrl = "https://brightsteptech.com/apps/deed-plotter/privacy/";
        public const string EulaUrl = "https://brightsteptech.com/apps/deed-plotter/eula/";
        public const string StoreUrl = "";
        public const string StoreFallbackUrl = "https://marketplace.autodesk.com/";
        /// <summary>Empty = trial only, no entitlement call. RELEASE=1 ./build.sh fails while empty.</summary>
        public const string MarketplaceAppId = "";
        public const string SigningSalt = "dpl-3b9e51c7-autocad";
        public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;

        public const string CmdPlot = "DEEDPLOT";
        public const string CmdEdit = "DEEDEDIT";
        public const string CmdWrite = "DEEDWRITE";

        public const string Layer = "V-DEED";
        public const string LayerText = "V-DEED-TEXT";
        public const string LayerGap = "V-DEED-GAP";
        /// <summary>Extension-dictionary key on the plotted polyline (Xrecord: the call table, source text, settings).</summary>
        public const string DictKey = "BRIGHTSTEP_DEED";

        public const string NotASurvey = "A plot of the record description. It is not a boundary survey.";
        public const string Unitless = "This drawing has no units set (INSUNITS). Set it to feet or meters with the UNITS command, then run the command again.";
        public const string WrongUnits = "Deed Plotter works in drawings set to feet or meters. Set the units with the UNITS command, then run the command again.";
        public const string PaperSpace = "You're in a paper space layout. Switch to the Model tab and run the command again.";
        public const string Cancelled = "Canceled. Nothing was changed.";
        public const string OcrUnavailable = "Reading a PDF or image isn't available on this PC (Windows OCR with English didn't start). Copy the deed text and paste it into the box instead.";

        public static string NothingChanged(string status, string message)
        {
            string reason;
            switch (status ?? "")
            {
                case "OnLockedLayer": reason = "a layer it had to change is locked. Unlock the V-DEED layers and try again."; break;
                case "": reason = string.IsNullOrWhiteSpace(message) ? "an unexpected error." : message.Trim(); break;
                default: reason = "AutoCAD reported \"" + status + "\"" + (string.IsNullOrWhiteSpace(message) || message == status ? "." : ": " + message.Trim()); break;
            }
            return "Nothing was changed. The reason: " + reason;
        }

        public static string AboutText(string version) =>
            Name + " " + version + "\nBrightstep Tech Inc\n\nSupport: " + SupportEmail + "\n" + SupportUrl +
            "\nPrivacy: " + PrivacyUrl + "\nLicense agreement: " + EulaUrl;
    }
}
