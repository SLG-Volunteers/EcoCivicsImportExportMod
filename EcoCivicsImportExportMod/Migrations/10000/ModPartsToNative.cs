using System.Collections.Generic;

using Newtonsoft.Json.Linq;

namespace Eco.Mods.CivicsImpExp.Migrations._10000
{
    using Shared.Utils;

    /// <summary>Civics made with the Smart Tax and Law Extensions mods, on a server that replaced them with the game's own debt system.</summary>
    public class ModPartsToNative : ICivicsImpExpMigratorV1
    {
        private readonly ModPartConverter converter = new(typeName => ReflectionUtils.GetTypeFromFullName(typeName) != null);

        public bool ShouldMigrate(JObject obj) => converter.HasConvertibleParts(obj);

        public bool ApplyMigration(JObject obj, IList<string> outMigrationReport) => converter.ConvertAll(obj, outMigrationReport);
    }
}
