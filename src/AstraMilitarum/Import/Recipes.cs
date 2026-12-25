using System;
using System.Collections.Generic;
using System.Linq;

namespace AstraMilitarum.Import
{
    /// <summary>One converted model: which old game it needs and how it is made.</summary>
    internal sealed class Recipe
    {
        /// <summary>Stem of the files it writes. The plugin looks its models up by this name.</summary>
        public string Name;
        /// <summary>1: Dawn of War Gold, 2: Dawn of War II: Retribution.</summary>
        public int Game;
        public Action<Workshop> Make;
    }

    internal static class Recipes
    {
        private const string Structures1 = "art/ebps/races/imperial_guard/structures/", Guard2 = "art/race_ig/", Gear2 = Guard2 + "troops_wargear/";

        public static readonly List<Recipe> All = new List<Recipe>
        {
            // ---- buildings: scaled to the footprint of the building they stand in for, gate towards +Z where units leave ----
            Building1("infantry_command", "guard_infantry", 2.1f, 25, Built),
            Building1("tactica_control", "guard_tactica", 1.7f, 0, s => s == "tactica_barriers" ? null : Built(s)),   // its tank traps would stand in the way
            Building1("mechanized_command", "guard_mechanized", 1.75f, -90, Built),
            Building1("armoured_command", "guard_mars_pattern", 1.7f, -90, Built),
            // the listening post grows with its two upgrades: a gun turret, then a bigger one
            Building1("vox_relay_1", "guard_listening_post", 1.4f, 0, s => s == "listening_post" ? "" : null),
            Building1("vox_relay_2", "guard_listening_post", 1.4f, 0, s => s == "listening_post" || s.StartsWith("addon_1", StringComparison.Ordinal) ? "" : null),
            Building1("vox_relay_3", "guard_listening_post", 1.4f, 0, s => s == "listening_post" || s.StartsWith("addon_2", StringComparison.Ordinal) || s == "addon_1_sandbags" ? "" : null),
            new Recipe { Name = "plasma_generator", Game = 2, Make = w => w.Building2("plasma_generator", M34.Scale(0.95f), Everything, Guard2 + "structures/ig_plasma_generator/ig_plasma_generator") },
            // the landing pad beside the second game's headquarters, without the tower and the parked Valkyrie; its deck at the height units walk on
            new Recipe { Name = "landing_pad", Game = 2, Make = w => w.Building2("landing_pad", M34.Scale(1.3f).At(new V3(13.27f * 1.3f, 0.35f, 0)), PadOnly, Guard2 + "structures/ig_base/ig_base") },
            // ---- people --------------------------------------------------------------------------------------------------
            new Recipe { Name = "kasrkin", Game = 2, Make = Kasrkin },
            new Recipe { Name = "commissar", Game = 2, Make = Commissar },
        };

        private static Recipe Building1(string name, string model, float scale, float yaw, Func<string, string> parts) =>
            new Recipe { Name = name, Game = 1, Make = w => w.Building1(name, Structures1 + model, M34.Yaw(yaw) * M34.Scale(scale), parts) };

        private static bool Everything(SourceMesh m, string bone) => true;

        private static bool PadOnly(SourceMesh m, string bone) => m.Material.EndsWith("ig_hq_landingpad", StringComparison.Ordinal)
            || m.Material.EndsWith("ig_hq_accessories", StringComparison.Ordinal) && bone.StartsWith("bone_flap", StringComparison.Ordinal);

        /// <summary>The first game keeps the cranes, crates and the dropship of the build animation in the building's file.</summary>
        private static string Built(string slice)
        {
            foreach (string gear in new[] { "scaffolding", "attachment", "mech_arm", "railing", "fuel_tank", "turbine", "crate", "placeholder", "valkyrie" })
                if (slice.StartsWith(gear, StringComparison.Ordinal)) return null;
            return "";
        }

        /// <summary>The rifle frame of the second game on the new right hand: the barrel stays on -X, the other two axes swap.</summary>
        private static BoneMove Rifle(SourceModel old, float scale)
        {
            var swap = new M34(new V3(1, 0, 0), new V3(0, 0, -1), new V3(0, 1, 0), new V3(0, 0.0785f, -0.0035f));
            return BoneMove.Rigid(Rig.GuardsmanRightHand * swap * M34.Scale(scale) * old.Bones["bip01 r weapon"].World.Inverse());
        }

        private static void Kasrkin(Workshop w)
        {
            var old = Dow2Model.Load(w.Dow2, Guard2 + "troops/gaurdsman/guardsman", Gear2 + "armour/stormtrooper_armour/stormtrooper_armour",
                                     Gear2 + "heads/stormtrooper/stormtrooper", Gear2 + "weapons_ranged/hellgun/hellgun");
            var r = new BipedRetarget(old, Rig.Guardsman);
            BoneMove gun = Rifle(old, 0.85f), back = r.Move("bip01 spine3");
            r.Set("bip01 r weapon", gun, ("att_R_hand", 1f));
            // the hose from the gun to the power pack hangs between the hand and the back
            string[] hose = { "bip01_hellgun_chain_01", "bip01_hellgun_chain_02", "bip01_hellgun_chain_03", "bip01_hellgun_chain_04", "bip01_hellgun_chain_nub", "bip01_hellgun_chain_06" };
            float[] toBack = { 0f, 0.25f, 0.5f, 0.75f, 0.9f, 1f };
            for (int i = 0; i < hose.Length; i++) r.Set(hose[i], BoneMove.Between(gun, back, toBack[i]), ("att_R_hand", 1 - toBack[i]), ("spline03_JNT", toBack[i]));
            // the spare magazine is only for the old reload animation; the armour is near black there and gets the Guard's drab here
            var pieces = old.Meshes.Select(m => m.Where(v => m.MainBone(v) != "bip01_hellgun_piece"));
            w.Unit("kasrkin", Rig.Guardsman, r.Skinner(), pieces, m => Surface.FromDow2(w.Dow2, old.Materials[m]).Tinted(2.1f, new V3(0.96f, 1f, 0.8f)), Workshop.Olive, Workshop.Khaki, 1024, r.PlantFeet);
        }

        private static void Commissar(Workshop w)
        {
            var old = Dow2Model.Load(w.Dow2, Guard2 + "troops/officers/general", Gear2 + "armour/lord_commissar_armour_common/lord_commissar_armour_common",
                                     Gear2 + "heads/commissar_lord/commissar_lord_head", Gear2 + "weapons_melee/ig_power_sabre_common/ig_power_sabre_common");
            var r = new BipedRetarget(old, Rig.Commander);
            // the greatcoat: four tails of three bones each, left to right around the back
            string[] tails = { "skirt_L_03", "skirt_L_04", "skirt_R_04", "skirt_R_03" };
            for (int i = 0; i < 12; i++) r.Set($"bip01_coat_l{i + 1:00}", null, ($"{tails[i / 3]}_cv_0{i % 3 + 1}_JNT", 1f));
            // the sabre goes to the hand that holds the commander's power sword, guard on guard
            V3 blade = new V3(-0.32f, 0.946f, 0.059f).Unit, across = new V3(0.918f, 0.294f, 0.265f);
            across = (across - blade * V3.Dot(across, blade)).Unit;
            var hilt = new M34(across, V3.Cross(blade, across), blade, V3.Zero);
            hilt = hilt.At(across * -0.265f + hilt.B * 0.025f + blade * 0.2f);
            var sabre = Rig.CommanderLeftHand * M34.Scale(0.75f).At(new V3(0, 0, 0.06f)) * hilt.Inverse() * old.Bones["bip01 r weapon"].World.Inverse();
            r.Set("bip01 r weapon", BoneMove.Rigid(sabre), ("att_L_hand", 1f));
            w.Unit("commissar", Rig.Commander, r.Skinner(), old.Meshes, m => Surface.FromDow2(w.Dow2, old.Materials[m]).Tinted(1.3f, V3.One), Workshop.Olive, Workshop.Khaki, 1024, r.PlantFeet);
        }
    }
}
