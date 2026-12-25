using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json.Linq;

namespace Eco.Mods.CivicsImpExp.Migrations._10000
{
    using Shared.Utils;

    /// <summary>Drops items and species the server doesn't have from lists, as they would import as empty entries that break the text of the civic.</summary>
    public class MissingListEntries : ICivicsImpExpMigratorV1
    {
        public bool ShouldMigrate(JObject obj) => GetLists(obj).Any(x => GetMissing(x).Any());

        public bool ApplyMigration(JObject obj, IList<string> outMigrationReport)
        {
            var removed = new SortedSet<string>();
            var emptied = new SortedSet<string>();
            foreach (var entries in GetLists(obj).ToArray())
            {
                var missing = GetMissing(entries).ToArray();
                // An empty list matches everything, so removing the last entry would widen the civic.
                var names = missing.Select(x => x.Value<string>("value").Split('.')[^1]);
                if (missing.Length == entries.Count) { emptied.UnionWith(names); continue; }
                removed.UnionWith(names);
                foreach (var entry in missing) { entry.Remove(); }
            }
            if (removed.Count > 0) { outMigrationReport.Add($"Removed from lists, as this server doesn't have them: {string.Join(", ", removed)}"); }
            if (emptied.Count > 0) { outMigrationReport.Add($"Please check: a list holds nothing this server has, only {string.Join(", ", emptied)}"); }
            return removed.Count > 0;
        }

        private static IEnumerable<JArray> GetLists(JObject obj) => obj.GetNestedObjects().Select(x => x["entries"]).OfType<JArray>();

        private static IEnumerable<JObject> GetMissing(JArray entries)
            => entries.OfType<JObject>().Where(x => x.Value<string>("type") == "Type" && ReflectionUtils.GetTypeFromFullName(x.Value<string>("value")) == null);
    }
}
