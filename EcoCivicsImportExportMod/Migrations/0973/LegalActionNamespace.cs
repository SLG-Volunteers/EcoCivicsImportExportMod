using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json.Linq;

namespace Eco.Mods.CivicsImpExp.Migrations._0973
{
    using Shared.Utils;

    public class LegalActionNamespace : ICivicsImpExpMigratorV1
    {
        private const string OldNamespace = "Eco.Gameplay.Civics."; // Actions in a namespace below it were already moved.

        public bool ShouldMigrate(JObject obj)
            => GetVanillaLegalActions(obj)
                .Any();

        private bool IsVanillaLegalAction(string typeName)
            => !string.IsNullOrEmpty(typeName) && ((typeName.StartsWith(OldNamespace) && typeName.EndsWith("_LegalAction") && !typeName[OldNamespace.Length..].Contains('.')) || typeName == "Eco.Gameplay.Civics.SendNotice");

        private IEnumerable<JObject> GetVanillaLegalActions(JObject obj)
            => obj.GetNestedObjects().Where(x => IsVanillaLegalAction(x.Value<string>("type")));

        public bool ApplyMigration(JObject obj, IList<string> outMigrationReport)
        {
            bool didMigrate = false;
            foreach (var legalActionObj in GetVanillaLegalActions(obj))
            {
                var oldType = legalActionObj.Value<string>("type");
                var fixedType = $"Eco.Gameplay.Civics.LegalActions.{oldType[OldNamespace.Length..]}";
                legalActionObj["type"] = fixedType;
                outMigrationReport.Add($"Changed '{oldType}' to '{fixedType}'");
                didMigrate = true;
            }
            return didMigrate;
        }
    }
}
