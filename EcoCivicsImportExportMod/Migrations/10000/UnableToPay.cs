using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json.Linq;

namespace Eco.Mods.CivicsImpExp.Migrations._10000
{
    using Shared.Utils;

    /// <summary>
    /// 'Prevent if unable to pay' (yes or no) became 'If unable to pay' (take what is there, prevent the action or owe the rest).
    /// The game only converts it when it loads a save, so an imported law would owe the rest until the next restart.
    /// </summary>
    public class UnableToPay : ICivicsImpExpMigratorV1
    {
        private const string MoneyActions = "Eco.Gameplay.Civics.Laws.LegalActions.Money.";
        private const string GameValues = "Eco.Gameplay.Civics.GameValues.";
        private const string OldSetting = "PreventIfUnableToPay";

        private static readonly HashSet<string> actions = new() { MoneyActions + "Tax_LegalAction", MoneyActions + "Pay_LegalAction", MoneyActions + "TransferToAccount_LegalAction" };

        private readonly bool gameHasNewSetting = ReflectionUtils.GetTypeFromFullName(GameValues + "TakeAvailable") != null;

        private static bool HasOldSetting(JObject obj)
            => obj["type"] is JValue { Value: string typeName } && actions.Contains(typeName) && obj["properties"]?[OldSetting] is JObject;

        public bool ShouldMigrate(JObject obj) => gameHasNewSetting && obj.GetNestedObjects().Any(HasOldSetting);

        public bool ApplyMigration(JObject obj, IList<string> outMigrationReport)
        {
            var found = obj.GetNestedObjects().Where(HasOldSetting).ToArray();
            foreach (var action in found)
            {
                var properties = (JObject)action["properties"];
                properties["IfUnableToPay"] = Convert((JObject)properties[OldSetting]);
                properties.Remove(OldSetting);
            }
            if (found.Length > 0) { outMigrationReport.Add($"Converted {found.Length} 'Prevent if unable to pay' to 'If unable to pay'"); }
            return found.Length > 0;
        }

        // The same choices the game makes when it loads an older save.
        private static JObject Convert(JObject prevent) => prevent.Value<string>("type") switch
        {
            GameValues + "Yes" => Choice("PreventAction"),
            GameValues + "No"  => Choice("TakeAvailable"),
            _                  => Choice("UnableToPayWhen", new JProperty("Condition", prevent.DeepClone()), new JProperty("Then", Choice("PreventAction")), new JProperty("Otherwise", Choice("TakeAvailable"))),
        };

        private static JObject Choice(string type, params JProperty[] properties)
            => new(new JProperty("type", GameValues + type), new JProperty("properties", new JObject(properties)));
    }
}
