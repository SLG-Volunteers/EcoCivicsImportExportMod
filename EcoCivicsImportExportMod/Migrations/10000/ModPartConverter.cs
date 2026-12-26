using System;
using System.Collections.Generic;
using System.Linq;

using Newtonsoft.Json.Linq;

namespace Eco.Mods.CivicsImpExp.Migrations._10000
{
    /// <summary>
    /// Turns the legal actions and game values of the Smart Tax and Law Extensions mods into the game's own ones.
    /// Works on the json only, so neither mod has to be installed.
    /// </summary>
    public class ModPartConverter
    {
        private const string SmartTax = "Eco.Mods.SmartTax.";
        private const string LawExtensions = "Eco.Mods.LawExtensions.";
        private const string MoneyActions = "Eco.Gameplay.Civics.Laws.LegalActions.Money.";
        private const string GameValues = "Eco.Gameplay.Civics.GameValues.";
        private const string MoreGameValues = "Eco.Gameplay.Civics.GameValues.Values.";

        private delegate JObject Conversion(ModPart part);

        private static readonly Dictionary<string, (string TargetType, Conversion Convert)> conversions = new()
        {
            { SmartTax + "SmartTax_LegalAction", (MoneyActions + "Tax_LegalAction", ConvertTax) },
            { SmartTax + "SmartPay_LegalAction", (MoneyActions + "Pay_LegalAction", ConvertPay) },
            { SmartTax + "SmartRebate_LegalAction", (MoneyActions + "TaxCredit_LegalAction", ConvertRebate) },
            { SmartTax + "SmartTransfer_LegalAction", (MoneyActions + "TransferToCitizen_LegalAction", ConvertTransfer) },
            { SmartTax + "OwedTaxes", (GameValues + "DebtOwed", ConvertOwedTaxes) },
            { SmartTax + "OwedPayments", (GameValues + "DebtOwedTo", ConvertOwedPayments) },
            { SmartTax + "QueryTaxesIssued", (GameValues + "ChargedByLaws", part => ConvertIssued(part, "Tax", "FilterTargetAccount", "FilterTaxCode")) },
            { SmartTax + "QueryPaymentsIssued", (GameValues + "ChargedByLaws", part => ConvertIssued(part, "Payment", "FilterSourceAccount", "FilterPaymentCode")) },

            { LawExtensions + "GovernmentAccountHolding", (MoreGameValues + "GovernmentAccountFunds", part => part.Create(("Account", part["Account"]), ("Currency", part["Currency"]))) },
            { LawExtensions + "LayerValueAt", (MoreGameValues + "WorldLayerValue", part => part.Create(("Location", part["Location"]), ("Layer", part["WorldLayer"]))) },
            { LawExtensions + "CitizenPopulation", (MoreGameValues + "CitizenCount", part => part.Create(("Citizens", part["Target"]))) },
            { LawExtensions + "HeightAt", (MoreGameValues + "LocationY", part => part.Create(("Location", part["Location"]))) },
            { LawExtensions + "XCoordAt", (MoreGameValues + "LocationX", part => part.Create(("Location", part["Location"]))) },
            { LawExtensions + "ZCoordAt", (MoreGameValues + "LocationZ", part => part.Create(("Location", part["Location"]))) },
            { LawExtensions + "CitizenSkillCount", (MoreGameValues + "SkillCount", ConvertSkillCount) },
            { LawExtensions + "SkillRate", (MoreGameValues + "SkillGainRate", ConvertSkillRate) },
            { LawExtensions + "Nutrition", (MoreGameValues + "NutrientLevel", ConvertNutrition) },
            { LawExtensions + "DistanceToClosestWorldObject", (MoreGameValues + "DistanceToNearestObject", part => ConvertDistance(part, "Objects", "ObjectType")) },
            { LawExtensions + "DistanceToClosestPlant", (MoreGameValues + "DistanceToNearestPlant", part => ConvertDistance(part, "Species", "PlantType")) },
            { LawExtensions + "TurnOnMachines_LegalAction", ("Tweaks.TurnOnMachines_LegalAction", part => part.CreateAction(("Target", part["Target"]), ("ByPlayer", part["ByPlayer"]), ("ByLaw", part["ByLaw"]))) },
        };

        private readonly Func<string, bool> typeExists;

        /// <param name="typeExists">Whether the server knows a type, by its full name.</param>
        public ModPartConverter(Func<string, bool> typeExists)
        {
            this.typeExists = typeExists;
        }

        /// <summary>A part is only converted when its mod is gone and the game has its counterpart, so servers still running the mods import it unchanged.</summary>
        private bool ShouldConvert(JObject obj)
            => obj["type"] is JValue { Value: string typeName }
            && conversions.TryGetValue(typeName, out var conversion)
            && !typeExists(typeName)
            && typeExists(conversion.TargetType);

        public bool HasConvertibleParts(JObject civic)
            => civic.GetNestedObjects().Any(ShouldConvert);

        /// <summary>Converts every part inside <paramref name="civic"/>, reporting how many of each kind and what couldn't be carried over exactly.</summary>
        public bool ConvertAll(JObject civic, IList<string> report)
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var notes = new List<string>();
            ConvertInside(civic, civic.Value<string>("name"), counts, notes);
            foreach (var pair in counts) { report.Add($"Converted {pair.Value} {pair.Key}"); }
            foreach (var note in notes.Distinct()) { report.Add($"Please check: {note}"); }
            return counts.Count > 0;
        }

        // Innermost parts first, so a converted part never holds an unconverted one.
        private void ConvertInside(JToken token, string civicName, IDictionary<string, int> counts, IList<string> notes)
        {
            foreach (var child in token.Children().ToArray()) { ConvertInside(child, civicName, counts, notes); }
            if (token is not JObject obj || !ShouldConvert(obj)) { return; }

            var typeName = obj.Value<string>("type");
            var (targetType, convert) = conversions[typeName];
            obj.Replace(convert(new ModPart(obj, targetType, civicName, notes)));

            var label = $"'{ShortName(typeName)}' to '{ShortName(targetType)}'";
            counts[label] = counts.TryGetValue(label, out var count) ? count + 1 : 1;
        }

        private static string ShortName(string typeName) => typeName[(typeName.LastIndexOf('.') + 1)..];

        #region Smart Tax

        private static JObject ConvertTax(ModPart part)
            => part.CreateAction(
                ("Targets", part["Target"]),
                ("Amount", part["Amount"]),
                ("AmountIsFor", AmountIsFor(part)),
                ("Currency", part["Currency"]),
                ("PayIntoGovernmentAccount", part["TargetBankAccount"]),
                ("TaxName", part.CodeOrCivicName("TaxCode")),
                ("IfUnableToPay", OweTheRest()),
                ("DeferCollection", part["Suspended"] ?? Bool(false)), // Only a suspended tax waits, for another tax into the same account.
                ("ReleaseWithAnotherTax", part["Suspended"] ?? Bool(false)),
                ("Silent", part["Silent"] ?? Bool(false)));

        private static JObject ConvertPay(ModPart part)
            => part.CreateAction(
                ("Recipients", part["Target"]),
                ("Amount", part["Amount"]),
                ("AmountIsFor", AmountIsFor(part)),
                ("Currency", part["Currency"]),
                ("PayFromGovernmentAccount", part["SourceBankAccount"]),
                ("OnlyFromThisAccount", Bool(true)), // The mod kept a payment owed until its account had money again.
                ("TaxName", part.CodeOrCivicName("PaymentCode")),
                ("IfUnableToPay", OweTheRest()),
                ("Silent", part["Silent"] ?? Bool(false)));

        private static JObject ConvertRebate(ModPart part)
            => part.CreateAction(
                ("Targets", part["Target"]),
                ("Amount", part["Amount"]),
                ("AmountIsFor", AmountIsFor(part)),
                ("Currency", part["Currency"]),
                ("GovernmentAccount", part["TargetBankAccount"]),
                ("TaxName", part.CodeOrCivicName("RebateCode")),
                ("Silent", part["Silent"] ?? Bool(false)));

        private static JObject ConvertTransfer(ModPart part)
            => part.CreateAction(
                ("Payers", part["Target"]),
                ("Recipients", part["Recipient"]),
                ("Amount", part["Amount"]),
                ("AmountIsFor", AmountIsFor(part)),
                ("Currency", part["Currency"]),
                ("TaxName", part.CodeOrCivicName("TransferCode")),
                ("IfUnableToPay", OweTheRest()),
                ("Silent", part["Silent"] ?? Bool(false)));

        // Taxes the mod issued counted at once, native suspended ones only once they are collected: count both.
        private static JObject ConvertOwedTaxes(ModPart part)
        {
            if (part.Flag("ConsiderRebates") != true) { part.Note("'Owed Taxes' could leave rebates out. 'Debt Owed' always has tax credits taken off"); }
            return part.Create(
                ("Kind", "Tax"),
                ("Citizen", part["Citizen"]),
                ("ToAccount", part["TargetAccount"]),
                ("Currency", part["Currency"]),
                ("IncludePending", true));
        }

        private static JObject ConvertOwedPayments(ModPart part)
            => part.Create(
                ("Kind", "Payment"),
                ("Citizen", part["Citizen"]),
                ("FromAccount", part["SourceAccount"]),
                ("Currency", part["Currency"]));

        private static JObject ConvertIssued(ModPart part, string kind, string accountKey, string codeKey)
        {
            if (kind == "Tax" && part[accountKey] == null) { part.Note("'Query Taxes Issued' without an account also counted transfers. 'Charged or Paid by Laws' only counts taxes here"); }
            var (hours, rangeType) = TimeRange(part);
            return part.Create(
                ("Kind", kind),
                ("Citizens", part["Target"]),
                ("Account", part[accountKey]),
                ("TaxName", part[codeKey]),
                ("Currency", part["Currency"]),
                ("TimeRangeInHours", Number(hours)),
                ("TimeRangeType", rangeType));
        }

        /// <summary>The mod counted whole days between two days, in either order. The game counts hours back from now, 0 for all time.</summary>
        private static (float Hours, string RangeType) TimeRange(ModPart part)
        {
            const string CountBack = "CountBackFromPresentTime";
            const string CurrentBlock = "CurrentTimeBlock";

            var start = part["IntervalStart"];
            var end = part["IntervalEnd"];
            var other = Constant(start) == 0f ? end : Constant(end) == 0f ? start : null;
            if (other != null && IsType(other, MoreGameValues + "WorldAgeInDays")) { return (0f, CountBack); } // From the first day until today, counted from either side.
            if (part.Flag("IntervalRelative") == true && Constant(other) is float value && MathF.Floor(value + 0.5f) is var days and >= 0f)
            {
                if (days == 0f) { return (24f, CurrentBlock); }
                part.Note($"the last {days} days now count back {(days + 1) * 24} hours from the present, so they can start up to a day earlier");
                return ((days + 1) * 24, CountBack);
            }
            part.Note("a time range has no counterpart in the game and now counts all time");
            return (0f, CountBack);
        }

        /// <summary>The mod charged or paid every member of a group the full amount, the game splits it unless told otherwise.</summary>
        private static JToken AmountIsFor(ModPart part) => IsOneCitizen(part["Target"]) ? "TheWholeGroup" : "EachCitizen";

        // Smart Tax's targets from the trigger are citizens, and the Companies mod's aliases stand for one citizen or company each.
        private static bool IsOneCitizen(JToken target)
            => target is not JObject obj
            || obj.Value<string>("type") is not string typeName
            || typeName == "GameValueContext"
            || (typeName == "GameValueWrapper" && IsType(obj["value"], "Eco.Gameplay.Players.User"))
            || typeName.StartsWith("Eco.Mods.Companies.") && (typeName.EndsWith("LegalPersonAlias") || typeName.EndsWith("CitizenOrCompanyAlias"));

        #endregion

        #region Law Extensions

        private static JObject ConvertSkillCount(ModPart part)
        {
            var includeUnspecialised = part.Flag("IncludeUnspecialised");
            if (includeUnspecialised == null) { part.Note("a skill count chose by formula whether to count skills without a level. It now leaves them out"); }
            return part.Create(("Citizen", part["Citizen"]), ("Count", includeUnspecialised == true ? "Learned" : "Specialized"));
        }

        private static JObject ConvertSkillRate(ModPart part)
        {
            var food = part.Flag("ConsiderFood");
            var housing = part.Flag("ConsiderHousing");
            if (food == null || housing == null) { part.Note("a skill rate chose by formula what to count. It now counts food and housing"); }
            if (food == false && housing == false) { return Number(0f); }
            var source = food == true && housing == false ? "Food" : food == false && housing == true ? "Housing" : "Total";
            return part.Create(("Citizen", part["Citizen"]), ("Source", source));
        }

        private static JObject ConvertNutrition(ModPart part)
        {
            var flags = new[] { ("Carbs", part.Flag("ConsiderCarbs")), ("Protein", part.Flag("ConsiderProtein")), ("Fat", part.Flag("ConsiderFat")), ("Vitamins", part.Flag("ConsiderVits")) };
            if (flags.Any(x => x.Item2 == null)) { part.Note("a nutrition value chose a nutrient by formula. It now always counts it"); }
            var nutrients = flags.Where(x => x.Item2 != false).Select(x => x.Item1).ToArray();
            JObject Level(string nutrient) => part.Create(("Citizen", part["Citizen"]), ("Nutrient", nutrient));

            if (nutrients.Length == 0) { return Number(0f); }
            if (nutrients.Length == flags.Length) { return Level("Total"); }
            return nutrients.Select(Level).Aggregate((sum, level) => Value(GameValues + "Arithmetic", ("LeftNumber", sum), ("Operation", "Add"), ("RightNumber", level)));
        }

        private static JObject ConvertDistance(ModPart part, string listKey, string oldListKey)
            => part.Create(
                ("Location", part["Location"]),
                (listKey, part[oldListKey]),
                ("IgnoreAtLocation", part["IgnoreAtLocation"] ?? Bool(false)),
                ("IncludeHeight", true));

        #endregion

        #region Json

        private static JObject Value(string type, params (string Key, JToken Value)[] properties)
            => new(new JProperty("type", type), new JProperty("properties", new JObject(properties.Select(x => new JProperty(x.Key, x.Value)))));

        private static JObject Number(float number) => new(new JProperty("type", "GameValueWrapper"), new JProperty("value", number));

        private static JObject Bool(bool value) => Value(GameValues + (value ? "Yes" : "No"));

        private static JObject OweTheRest() => Value(GameValues + "OweTheRest");

        private static bool IsType(JToken token, string type) => token is JObject obj && obj.Value<string>("type") == type;

        private static float? Constant(JToken token)
            => IsType(token, "GameValueWrapper") && token["value"] is JValue { Type: JTokenType.Float or JTokenType.Integer } value ? value.Value<float>() : null;

        /// <summary>One legal action or game value of a mod, with what its conversion needs.</summary>
        private class ModPart
        {
            private readonly JObject properties;
            private readonly string targetType;
            private readonly string civicName;
            private readonly IList<string> notes;

            public ModPart(JObject source, string targetType, string civicName, IList<string> notes)
            {
                properties = source["properties"] as JObject ?? new JObject();
                this.targetType = targetType;
                this.civicName = civicName;
                this.notes = notes;
            }

            /// <summary>The property's value, or null when it is missing or not set.</summary>
            public JToken this[string key] => properties[key] is { Type: not JTokenType.Null } value ? value : null;

            /// <summary>A yes or no that doesn't depend on anything, else null.</summary>
            public bool? Flag(string key) => IsType(this[key], GameValues + "Yes") ? true : IsType(this[key], GameValues + "No") ? false : null;

            /// <summary>Smart Tax used the law's name for actions without a code.</summary>
            public JToken CodeOrCivicName(string key) => string.IsNullOrEmpty(this[key]?.Value<string>()) ? civicName : this[key];

            public void Note(string note) => notes.Add(note);

            public JObject Create(params (string Key, JToken Value)[] values) => Value(targetType, values);

            public JObject CreateAction(params (string Key, JToken Value)[] values)
            {
                var action = Create(values.Append(("InfoboxOnSuccess", this["InfoboxOnSuccess"] ?? Bool(false))).ToArray());
                action.Property("type").AddAfterSelf(new JProperty("reference", false));
                return action;
            }
        }

        #endregion
    }
}
