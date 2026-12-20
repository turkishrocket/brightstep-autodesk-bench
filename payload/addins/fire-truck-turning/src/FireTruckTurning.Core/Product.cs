using System;

namespace FireTruckTurning.Core
{
    /// <summary>Name, ids, contacts and user-facing texts. build.sh reads the const string lines below.</summary>
    public static class Product
    {
        public const string Name = "Fire Truck Turning for AutoCAD";
        /// <summary>Folder, record-store and AppName id. Never change it after release (the trial record is keyed on it).</summary>
        public const string Id = "FireTruckTurning";
        public const string SupportEmail = "contact@brightsteptech.com";
        public const string SupportUrl = "https://brightsteptech.com/apps/fire-truck-turning/support/";
        public const string PrivacyUrl = "https://brightsteptech.com/apps/fire-truck-turning/privacy/";
        public const string EulaUrl = "https://brightsteptech.com/apps/fire-truck-turning/eula/";
        public const string StoreUrl = "";
        public const string StoreFallbackUrl = "https://marketplace.autodesk.com/";
        /// <summary>Empty = trial only, no entitlement call. RELEASE=1 ./build.sh fails while empty.</summary>
        public const string MarketplaceAppId = "";
        public const string SigningSalt = "ftt-4b81e0c7-autocad";
        public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;

        /// <summary>Draw a turn (asks for the vehicle the first time).</summary>
        public const string CmdTurn = "FIRETRUCK";
        /// <summary>Recompute every turn in the drawing from its stored inputs.</summary>
        public const string CmdUpdate = "FIRETRUCKUPDATE";
        /// <summary>Add, change or pick the vehicle (library).</summary>
        public const string CmdVehicle = "FIRETRUCKVEHICLE";

        public const string LayerEnvelope = "C-TURN-ENVL";
        public const string LayerWheels = "C-TURN-WHEL";
        public const string LayerVehicle = "C-TURN-VEHI";
        public const string LayerConflict = "C-TURN-CONF";
        public const string LayerTable = "C-TURN-TABL";

        /// <summary>Named-object-dictionary key holding one Xrecord per turn (its inputs).</summary>
        public const string DictKey = "BRIGHTSTEP_FIRETRUCK_TURNS";
        /// <summary>XData application name on every object we draw (value: the turn id).</summary>
        public const string XDataApp = "BRIGHTSTEP_FIRETRUCK";

        public const string Unitless = "This drawing has no length units set (INSUNITS). A turning exhibit needs a known scale: set inches, feet, millimeters, centimeters or meters with the UNITS command, then run the command again.";
        public const string PaperSpace = "You're in a paper space layout. Switch to the Model tab and run the command again.";
        public const string Cancelled = "Canceled. Nothing was changed.";

        public static string AboutText(string version) =>
            Name + " " + version + "\nBrightstep Tech Inc\n\nSupport: " + SupportEmail + "\n" + SupportUrl +
            "\nPrivacy: " + PrivacyUrl + "\nLicense agreement: " + EulaUrl;
    }
}
