using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;

namespace FireAlarmCalcs.Core
{
    /// <summary>JSON for the office tables file and the drawing setup (stored as text in the drawing). No third-party library.</summary>
    public static class JsonFile
    {
        static DataContractJsonSerializer Ser<T>() => new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });

        public static string Write<T>(T value)
        {
            using (var ms = new MemoryStream()) { Ser<T>().WriteObject(ms, value); return Encoding.UTF8.GetString(ms.ToArray()); }
        }

        public static T Read<T>(string text) where T : class
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text))) return (T)Ser<T>().ReadObject(ms);
        }

        /// <summary>Saves the office tables. Refuses (and writes nothing) when any device row has a problem: a row without a
        /// full citation, currents or name cannot be saved (SPEC story 2).</summary>
        public static List<string> SaveOffice(OfficeTables t, Stream output)
        {
            var problems = OfficeProblems(t);
            if (problems.Count > 0) return problems;
            var bytes = Encoding.UTF8.GetBytes(Write(t));
            output.Write(bytes, 0, bytes.Length);
            return problems;
        }

        public static List<string> OfficeProblems(OfficeTables t)
        {
            var p = new List<string>();
            foreach (var d in t.Devices) foreach (var why in d.Problems()) p.Add("Device row \"" + (string.IsNullOrWhiteSpace(d.Name) ? "(no name)" : d.Name) + "\" " + why + ".");
            foreach (var g in t.Devices.Where(d => !string.IsNullOrWhiteSpace(d.Name)).GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                p.Add("Device row \"" + g.Key + "\" is in the table twice.");
            foreach (var b in t.BatteriesAh) { var e = Ranges.Check(Field.BatteryAh, b); if (e != null) p.Add("Battery size " + e + "."); }
            return p;
        }

        /// <summary>The greyed example row shown in an empty table. Never saved, never counted.</summary>
        public static DeviceRow ExampleRow() => new DeviceRow
        {
            Name = "Example horn strobe (example, not a real device)", Type = DeviceType.NacAppliance, StandbyMa = 0, AlarmMa = 100, MinVolts = 16, Setting = "15 cd",
            Citation = new Citation { Maker = "example, not a real device", Model = "-", DataSheet = "-", Revision = "-", Page = "-" }
        };
        public static bool IsExample(DeviceRow d) => d?.Name != null && d.Name.IndexOf("example, not a real device", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
