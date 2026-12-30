using System;
using Il2CppInterop.Runtime.InteropTypes;
using KingArt.Data;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// M2.6 ownership rule (final recipe §2, D16): before every M2.6 write into a copied object, that object is pointer-compared
    /// with its vanilla source. Object.Instantiate may keep a [SerializeReference] object shared, and a write into it would change
    /// vanilla data for every faction. M2.4 code is not retrofitted.
    /// </summary>
    internal static partial class IgContent
    {
        /// <summary>True only when both exist and are one native object. Null is "not shared": an empty serialized list can come
        /// back null (Conds(), IgTiers), and comparing its Pointer would throw. (Not named Shared: IgShared's class has that name.)</summary>
        private static bool SameObject(Il2CppObjectBase a, Il2CppObjectBase b) => a != null && b != null && a.Pointer == b.Pointer;

        /// <summary>Throws before any write if one of the pairs is shared with vanilla.</summary>
        private static void CheckOwn(string owner, params (Il2CppObjectBase Mine, Il2CppObjectBase Vanilla, string What)[] pairs)
        {
            foreach (var (m, v, what) in pairs) Check(!SameObject(m, v), $"{owner}: {what} is shared with vanilla");
        }

        /// <summary>A unit clone (or an unregistered donor copy) owns its system list, slot holder, slot wrapper and slot list, its
        /// gameplay-tag list and its spawnlord-tag list (all compared with src). Call before the first Add/RemoveAll/AddTag of M2.6.</summary>
        private static void CheckOwnUnitLists(UnitData clone, string src)
        {
            var v = Get<UnitData>(src);
            Check(clone.UnitySystemData?._list != null, clone.Identifier + ": no system list");
            var h = Find<UpgradeSlotsData>(clone.UnitySystemData);
            var vh = Find<UpgradeSlotsData>(v.UnitySystemData);
            CheckOwn(clone.Identifier + " vs " + src,
                (clone.UnitySystemData, v.UnitySystemData, "system list wrapper"), (clone.UnitySystemData._list, v.UnitySystemData?._list, "system list"),
                (h, vh, "slot holder"), (h?.UpgradeSlots, vh?.UpgradeSlots, "slot wrapper"), (h?.UpgradeSlots?._list, vh?.UpgradeSlots?._list, "slot list"),
                (clone.GameplayTags, v.GameplayTags, "gameplay tags"), (clone.SpawnlordTags, v.SpawnlordTags, "spawnlord tags"));
        }

        /// <summary>The one slot of an unregistered donor copy that matches pick; throws unless it and its option list are the copy's
        /// own (compared with every slot of the vanilla unit).</summary>
        private static UpgradeSlotData OwnSlot(UnitData copy, string src, Func<UpgradeSlotData, bool> pick, string what)
        {
            UpgradeSlotData found = null;
            foreach (var s in HeroSlots(copy)) if (s != null && pick(s)) { Check(found == null, $"{src}: two slots match {what}"); found = s; }
            Check(found != null, $"{src}: no slot {what}");
            foreach (var vs in HeroSlots(Get<UnitData>(src)))
                CheckOwn($"{src} slot {what}", (found, vs, "slot"), (found.AvailableUpgradeOptions, vs?.AvailableUpgradeOptions, "option wrapper"),
                         (found.AvailableUpgradeOptions?._list, vs?.AvailableUpgradeOptions?._list, "option list"));
            return found;
        }

        /// <summary>An unregistered Instantiate copy of a registered object (a donor of components, never registered itself).</summary>
        private static T DonorCopy<T>(string id) where T : AbstractScriptableData<T> =>
            UnityEngine.Object.Instantiate(Get<T>(id).Cast<UnityEngine.Object>()).Cast<T>();

        /// <summary>A vanilla print changed: never retried on new copies (TryPart leaves the part out).</summary>
        private sealed class VanillaChangedException : InvalidOperationException { internal VanillaChangedException(string m) : base(m) { } }

        private static void CheckVanilla(string before, string after, string what)
        {
            if (before != after) throw new VanillaChangedException($"{what}: an edit reached vanilla data (before: {before}; after: {after})");
        }
    }
}
