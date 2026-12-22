using System;

namespace GasPipeSizing.Core
{
    /// <summary>Name, ids, contacts and user-facing texts. build.sh reads the const string lines below.</summary>
    public static class Product
    {
        public const string Name = "Gas Pipe Sizing for AutoCAD";
        /// <summary>Folder, record-store and AppName id. Never change it after release (the trial record is keyed on it).</summary>
        public const string Id = "GasPipeSizing";
        public const string SupportEmail = "contact@brightsteptech.com";
        public const string SupportUrl = "https://brightsteptech.com/apps/gas-pipe-sizing-autocad/support/";
        public const string PrivacyUrl = "https://brightsteptech.com/apps/gas-pipe-sizing-autocad/privacy/";
        public const string EulaUrl = "https://brightsteptech.com/apps/gas-pipe-sizing-autocad/eula/";
        public const string StoreUrl = "";
        public const string StoreFallbackUrl = "https://marketplace.autodesk.com/";
        /// <summary>Empty = trial only, no entitlement call. RELEASE=1 ./build.sh fails while empty.</summary>
        public const string MarketplaceAppId = "";
        public const string SigningSalt = "gps-3f9c71a2-autocad";
        public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;

        public const string Cmd = "GASSIZE";
        /// <summary>Layer of the size labels and the schedule table.</summary>
        public const string Layer = "G-GAS-SIZE";
        /// <summary>Named-object-dictionary key of the Xrecord holding the Btu/h name map and the schedule handle.</summary>
        public const string DictKey = "BRIGHTSTEP_GASPIPESIZING";
        /// <summary>Registered application name of the Xdata on our labels (tag + hash of the text we wrote).</summary>
        public const string RegApp = "BRIGHTSTEP_GPS";

        public const string Scope = "Sizes Schedule 40 steel for natural gas under 2 psi with 0.5 in w.c. drop by the longest length method of IFGC Table 402.4(2). Uses the length you drew in plan, plus the extra length you type; risers and fittings are not measured. Anything it cannot read is listed and gets no size. You or your engineer check the result against your local code and utility.";
        public const string Unitless = "This drawing has no unit set (INSUNITS 0). Pick the unit it was drawn in under Drawing unit; nothing is sized until you do.";
        public static string UnitsNote(int insunits) => Units.Known(insunits) ? null : insunits == 0 ? Unitless
            : "This drawing's unit (INSUNITS " + insunits + ") isn't inches, feet, millimeters, centimeters or meters. Pick the unit it was drawn in under Drawing unit; nothing is sized until you do.";
        /// <summary>The blocking Check row when the sizer gets no known unit (QA r2 M3).</summary>
        public static string UnitNotSet(int insunits) => (insunits == 0 ? "The drawing has no unit set (INSUNITS 0)" : "The drawing's unit (INSUNITS " + insunits + ") is not one this tool reads") +
            ": pick the unit it was drawn in under Drawing unit, then press Size again. Nothing is sized until then";
        public const string PaperSpace = "You're in a paper space layout. Switch to the Model tab (or a model space viewport) and run GASSIZE again.";
        public const string Cancelled = "Canceled. Nothing was changed.";

        public static string NothingChanged(string status, string message)
        {
            string reason;
            switch (status ?? "")
            {
                case "OnLockedLayer": reason = "the layer " + Layer + " is locked. Unlock it and try again."; break;
                case "": reason = string.IsNullOrWhiteSpace(message) ? "an unexpected error." : message.Trim(); break;
                default: reason = "AutoCAD reported \"" + status + "\"" + (string.IsNullOrWhiteSpace(message) || message == status ? "." : ": " + message.Trim()); break;
            }
            return "Nothing was changed. The reason: " + reason;
        }

        public static string AboutText(string version) =>
            Name + " " + version + "\nBrightstep Tech Inc\n\n" + Scope + "\n\nSupport: " + SupportEmail + "\n" + SupportUrl +
            "\nPrivacy: " + PrivacyUrl + "\nLicense agreement: " + EulaUrl;
    }
}
