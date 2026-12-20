using System;

namespace FireAlarmCalcs.Core
{
    /// <summary>Name, ids, contacts and user-facing texts. build.sh reads the const string lines below.</summary>
    public static class Product
    {
        public const string Name = "Fire Alarm Battery Calculation and Voltage Drop for AutoCAD";
        /// <summary>Folder, record-store and AppName id. Never change it after release (the trial record is keyed on it).</summary>
        public const string Id = "FireAlarmCalcs";
        public const string SupportEmail = "contact@brightsteptech.com";
        public const string SupportUrl = "https://brightsteptech.com/apps/fire-alarm-calcs/support/";
        public const string PrivacyUrl = "https://brightsteptech.com/apps/fire-alarm-calcs/privacy/";
        public const string EulaUrl = "https://brightsteptech.com/apps/fire-alarm-calcs/eula/";
        public const string StoreUrl = "";
        public const string StoreFallbackUrl = "https://marketplace.autodesk.com/";
        /// <summary>Empty = trial only, no entitlement call. RELEASE=1 ./build.sh fails while empty.</summary>
        public const string MarketplaceAppId = "";
        public const string SigningSalt = "fac-5b2e90d7-autocad";
        public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;

        public const string CmdMain = "FACALCS";
        public const string CmdAssign = "FACALCSASSIGN";
        public const string CmdLength = "FACALCSLENGTH";
        public const string CmdTables = "FACALCSTABLES";
        public const string CmdExcel = "FACALCSEXCEL";

        /// <summary>Layer of the placed tables.</summary>
        public const string Layer = "FA-CALCS";
        /// <summary>Registered app name of the circuit XData the user assigns, and of the tag on placed tables.</summary>
        public const string RegApp = "BRIGHTSTEP_FACALCS";
        /// <summary>Named-object-dictionary key of the drawing settings (panels, lengths, block mapping).</summary>
        public const string DictKey = "BRIGHTSTEP_FACALCS";

        /// <summary>The one line the SPEC asks for in help, EULA and Settings.</summary>
        public const string Responsibility = "This tool does the arithmetic; the designer of record checks the inputs, the adopted code edition and the data sheets.";
        public const string Cancelled = "Canceled. Nothing was changed.";

        public static string AboutText(string version) =>
            Name + " " + version + "\nBrightstep Tech Inc\n\n" + Responsibility + "\n\nSupport: " + SupportEmail + "\n" + SupportUrl +
            "\nPrivacy: " + PrivacyUrl + "\nLicense agreement: " + EulaUrl;
    }
}
