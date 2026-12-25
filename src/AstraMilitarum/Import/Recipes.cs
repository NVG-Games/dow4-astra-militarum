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
        /// <summary>How the model sits for its cards: a unit's tall and square card, or a building's icon. Null: no card.</summary>
        public Portrait.Pose? Tall, Square, Icon;
        /// <summary>Parts of the model that the card leaves out (a sword that hangs in the air in the rest pose).</summary>
        public Func<V3, bool> CardWithout;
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
            new Recipe { Name = "plasma_generator", Game = 2, Make = w => w.Building2("plasma_generator", M34.Scale(0.95f), Everything, Guard2 + "structures/ig_plasma_generator/ig_plasma_generator"), Icon = new Portrait.Pose(32, 16, 1.05f, 0.5f, 0.5f) },
            // the landing pad beside the second game's headquarters, without the tower and the parked Valkyrie; its deck at the height units walk on
            new Recipe { Name = "landing_pad", Game = 2, Make = w => w.Building2("landing_pad", M34.Scale(1.3f).At(new V3(13.27f * 1.3f, 0.35f, 0)), PadOnly, Guard2 + "structures/ig_base/ig_base"), Icon = new Portrait.Pose(25, 34, 1.05f, 0.5f, 0.5f) },
            // ---- people --------------------------------------------------------------------------------------------------
            new Recipe { Name = "kasrkin", Game = 2, Make = w => Kasrkin(w, "kasrkin", "hellgun/hellgun", 0.85f), Tall = new Portrait.Pose(28, 4, 1.75f, 0.4f, 0.7f), Square = new Portrait.Pose(28, 4, 2.3f, 0.4f, 0.8f) },
            new Recipe { Name = "kasrkin_meltagun", Game = 2, Make = w => Kasrkin(w, "kasrkin_meltagun", "meltagun_common/meltagun_common", 0.85f) },
            new Recipe { Name = "kasrkin_plasmagun", Game = 2, Make = w => Kasrkin(w, "kasrkin_plasmagun", "plasma_gun_common/plasma_gun_common", 0.85f) },
            new Recipe { Name = "sharpshooter", Game = 2, Make = Sharpshooter, Tall = new Portrait.Pose(28, 4, 1.75f, 0.4f, 0.7f), Square = new Portrait.Pose(28, 4, 2.3f, 0.4f, 0.8f) },
            new Recipe { Name = "commissar", Game = 2, Make = Commissar, Tall = new Portrait.Pose(20, 2, 1.9f, 0.5f, 0.72f), Square = new Portrait.Pose(20, 2, 2.7f, 0.5f, 0.84f), CardWithout = p => p.X < -0.42f && p.Y > 1.2f },
            // ---- vehicles, on the joints of the Rogal Dorn --------------------------------------------------------------
            new Recipe { Name = "leman_russ", Game = 2, Make = LemanRuss, Tall = new Portrait.Pose(38, 12, 2.3f, 0.64f, 0.5f), Square = new Portrait.Pose(38, 12, 1.35f, 0.6f, 0.55f) },
            new Recipe { Name = "chimera", Game = 2, Make = Chimera, Tall = new Portrait.Pose(38, 12, 2.3f, 0.64f, 0.5f), Square = new Portrait.Pose(38, 12, 1.35f, 0.6f, 0.55f) },
            new Recipe { Name = "hellhound", Game = 1, Make = Hellhound, Tall = new Portrait.Pose(38, 12, 2.3f, 0.64f, 0.5f), Square = new Portrait.Pose(38, 12, 1.35f, 0.6f, 0.55f) },
            new Recipe { Name = "basilisk", Game = 1, Make = Basilisk, Tall = new Portrait.Pose(38, 12, 2.3f, 0.62f, 0.5f), Square = new Portrait.Pose(38, 12, 1.35f, 0.6f, 0.55f) },
            // ---- in the air: hangs on the joint of the Space Marine Thunderhawk that flies for every faction ------------------
            new Recipe { Name = "valkyrie", Game = 2, Make = Valkyrie },
        };

        private static Recipe Building1(string name, string model, float scale, float yaw, Func<string, string> parts) =>
            new Recipe { Name = name, Game = 1, Make = w => w.Building1(name, Structures1 + model, M34.Yaw(yaw) * M34.Scale(scale), parts), Icon = new Portrait.Pose(32, 24, 1.12f, 0.5f, 0.5f) };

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
        /// <param name="lies">How the gun lies to its bone, when it is not along it.</param>
        private static BoneMove Rifle(SourceModel old, string bone, float scale, M34? lies = null)
        {
            var swap = new M34(new V3(1, 0, 0), new V3(0, 0, -1), new V3(0, 1, 0), new V3(0, 0.0785f, -0.0035f));
            return BoneMove.Rigid(Rig.GuardsmanRightHand * swap * M34.Scale(scale) * (lies ?? M34.Scale(1)) * old.Bones[bone].World.Inverse());
        }

        /// <param name="weapon">The gun's file in the second game's Guard armoury.</param>
        private static void Kasrkin(Workshop w, string name, string weapon, float scale)
        {
            var old = Dow2Model.Load(w.Dow2, Guard2 + "troops/gaurdsman/guardsman", Gear2 + "armour/stormtrooper_armour/stormtrooper_armour",
                                     Gear2 + "heads/stormtrooper/stormtrooper", Gear2 + "weapons_ranged/" + weapon);
            var r = new BipedRetarget(old, Rig.Guardsman);
            BoneMove gun = Rifle(old, "bip01 r weapon", scale), back = r.Move("bip01 spine3");
            r.Set("bip01 r weapon", gun, ("att_R_hand", 1f));
            // the hose from the hellgun to the power pack hangs between the hand and the back
            string[] hose = { "bip01_hellgun_chain_01", "bip01_hellgun_chain_02", "bip01_hellgun_chain_03", "bip01_hellgun_chain_04", "bip01_hellgun_chain_nub", "bip01_hellgun_chain_06" };
            float[] toBack = { 0f, 0.25f, 0.5f, 0.75f, 0.9f, 1f };
            for (int i = 0; i < hose.Length; i++) r.Set(hose[i], BoneMove.Between(gun, back, toBack[i]), ("att_R_hand", 1 - toBack[i]), ("spline03_JNT", toBack[i]));
            // the spare magazine is only for the old reload animation; the armour is near black there and gets the Guard's drab here
            var pieces = old.Meshes.Select(m => m.Where(v => m.MainBone(v) != "bip01_hellgun_piece"));
            w.Unit(name, Rig.Guardsman, r.Skinner(), pieces, m => m.Contains("stormtrooper") || m.Contains("hellgun")
                       ? Surface.FromDow2(w.Dow2, old.Materials[m]).Tinted(2.1f, new V3(0.96f, 1f, 0.8f)) : Surface.FromDow2(w.Dow2, old.Materials[m]),
                   Workshop.Olive, Workshop.Khaki, 1024, r.PlantFeet);
        }

        private static void Sharpshooter(Workshop w)
        {
            const string rifle = Gear2 + "weapons_ranged/sniper_rifle/ig_sniper_rifle", hand = "bip01 l weapon";
            var old = Dow2Model.Load(w.Dow2, Guard2 + "troops/gaurdsman/guardsman", Gear2 + "armour/cadian_armour_camo_1/cadian_armour_camo_1",
                                     Gear2 + "heads/cadian_trooper/cadian_trooper", rifle);
            var r = new BipedRetarget(old, Rig.Guardsman);
            // the old marksman holds it left-handed and askew to the bone; in its own file it lies like the other guns
            r.Set(hand, Rifle(old, hand, 0.85f, Dow2Model.Load(w.Dow2, rifle).Bones[hand].World), ("att_R_hand", 1f));
            w.Unit("sharpshooter", Rig.Guardsman, r.Skinner(), old.Meshes, m => Surface.FromDow2(w.Dow2, old.Materials[m]), Workshop.Olive, Workshop.Khaki, 1024, r.PlantFeet);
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

        // ---- vehicles ----------------------------------------------------------------------------------------------------
        // The Rogal Dorn's turret turns about x = 0, z = 0.07; each old turret is moved there, the hull stays under it. Tracks do not run.

        private const string Troops1 = "art/ebps/races/imperial_guard/troops/", Vehicles2 = Guard2 + "vehicles/", Turrets2 = Guard2 + "vehicles_wargear/";
        private static readonly float TurretZ = Rig.RogalDorn.Joints["turret_JNT"].Position.Z;

        /// <param name="rig">For a bone (or, for a rigid piece, its name): the joint it follows and how it gets to its place.</param>
        /// <param name="muzzles">Points for the guns' fire: a name and the bone whose foremost end is the muzzle.</param>
        private static void Vehicle(Workshop w, string name, SourceModel old, Func<string, (string Joint, M34 Place)> rig, Func<string, Surface> surface, params (string Point, string Bone)[] muzzles)
        {
            foreach (var m in old.Meshes.Where(m => m.Joint == null))
            {
                m.Palette = new[] { m.Name };
                m.Joint = new byte[4 * m.Count];
                m.Weight = Enumerable.Range(0, 4 * m.Count).Select(i => i % 4 == 0 ? 1f : 0f).ToArray();
            }
            var points = new List<(string, V3)>();
            foreach (var (point, bone) in muzzles)
            {
                var place = rig(bone).Place;
                var end = old.Meshes.SelectMany(m => Enumerable.Range(0, m.Count).Where(v => m.MainBone(v) == bone).Select(v => place.Point(m.Position[v]))).ToList();
                if (end.Count == 0) throw new System.IO.InvalidDataException($"{name}: no piece on {bone}");
                float front = end.Max(p => p.Z);
                var rim = end.Where(p => p.Z > front - 0.12f).ToList();
                points.Add((point, new V3((rim.Min(p => p.X) + rim.Max(p => p.X)) / 2, (rim.Min(p => p.Y) + rim.Max(p => p.Y)) / 2, front)));
            }
            var skinner = new Skinner(Rig.RogalDorn, b => BoneMove.Rigid(rig(b).Place), b => new[] { (rig(b).Joint, 1f) });
            w.Unit(name, Rig.RogalDorn, skinner, old.Meshes, surface, Workshop.Olive, Workshop.Khaki, 2048, null, points);
        }

        private static void Valkyrie(Workshop w)
        {
            var old = Dow2Model.Load(w.Dow2, Vehicles2 + "valkyrie/valkyrie");
            old.Meshes.RemoveAll(m => m.Material.EndsWith("crate", StringComparison.Ordinal));   // the old game drops a crate with it
            // the Thunderhawk is 41 m wide here, so this one is a fifth larger than the old tanks. On the ground the joint is 6.21 m up and 5.05 m
            // behind the middle; the landing gear stands on the ground then, and the hull lies over the middle
            const float s = 1.2f, gear = 3.06f;
            w.Rigid("valkyrie", old, M34.Scale(s).At(new V3(0, -6.206f - gear * s, 5.6f)), m => Surface.FromDow2(w.Dow2, old.Materials[m]), Workshop.Olive, Workshop.Khaki, 1024);
        }

        private static M34 Moved(float scale, float x, float z) => M34.Scale(scale).At(new V3(x, 0, z));

        private static void LemanRuss(Workshop w)
        {
            const float s = 0.8f;
            var old = Dow2Model.Load(w.Dow2, Vehicles2 + "leman_russ/leman_russ", Turrets2 + "leman_russ_battlecannon/lr_battlecannon", Turrets2 + "cupola_lemanruss/cupola_lemanruss");
            var pivot = old.Bones["rig_turret"].World.T;
            var place = Moved(s, -pivot.X * s, TurretZ - pivot.Z * s);
            Vehicle(w, "leman_russ", old, b => (b switch { "rig_turret" => "turret_JNT", "rig_vert_turret" => "main_gun_JNT", "rig_recoil_turret" => "oppress_recoil_JNT", _ => "root_JNT" }, place),
                    m => Surface.FromDow2(w.Dow2, old.Materials[m]), ("main", "rig_recoil_turret"), ("hull", "rig_m_recoil_turret"), ("left", "rig_l_recoil_turret"), ("right", "rig_r_recoil_turret"));
        }

        private static void Chimera(Workshop w)
        {
            const float s = 0.72f;
            var old = Dow2Model.Load(w.Dow2, Vehicles2 + "chimera/chimera", Turrets2 + "chimera_turret_multilaser/chimera_turret_multilaser");
            // its turret stands left of the middle and in front: hull and turret meet half way
            var pivot = old.Bones["rig_main_turret"].World.T;
            M34 hull = Moved(s, 0, (TurretZ - pivot.Z * s) / 2), turret = Moved(s, -pivot.X * s, TurretZ - pivot.Z * s);
            Vehicle(w, "chimera", old, b => b.StartsWith("rig_main_turret", StringComparison.Ordinal) ? ("turret_JNT", turret) : ("root_JNT", hull),
                    m => Surface.FromDow2(w.Dow2, old.Materials[m]), ("main", "rig_main_turret_barrel"), ("hull", "rig_frontgun_recoil"));
        }

        private static void Hellhound(Workshop w)
        {
            const float s = 1.28f;
            var old = Dow1Model.Load(w.Dow1, Troops1 + "hellhound", n => n != "hellhound_turret_light01");
            var pivot = old.Bones["hellhound_bone_04_aim_hor"].World.T;
            M34 hull = Moved(s, 0, (TurretZ - pivot.Z * s) / 2), turret = Moved(s, -pivot.X * s, TurretZ - pivot.Z * s);
            Vehicle(w, "hellhound", old, b => b == "hellhound_turret" || b == "hellhound_flamer" || b.StartsWith("hellhound_turret_light", StringComparison.Ordinal) ? ("turret_JNT", turret) : ("root_JNT", hull),
                    m => Surface.FromDow1(w.Dow1, m, 1), ("main", "hellhound_flamer"));
        }

        private static void Basilisk(Workshop w)
        {
            const float s = 1.28f;
            // the crew would stand like statues, the spare shell belongs to the reload animation
            var old = Dow1Model.Load(w.Dow1, Troops1 + "basilisk", n => !n.StartsWith("basilisk_operator", StringComparison.Ordinal) && n != "binoculars" && n != "basilisk_shell");
            var place = Moved(s, 0, 0.45f);
            // the gun has no turret: the whole vehicle turns to its target, so everything follows the hull, the barrel raised
            var pivot = old.Bones["bone_main_aim_vert"].World.T;
            var raised = place * M34.Identity.At(pivot) * M34.Rotation(new V3(1, 0, 0), -14f * MathF.PI / 180f) * M34.Identity.At(pivot * -1f);
            Vehicle(w, "basilisk", old, b => ("root_JNT", b.StartsWith("basilisk_barrel", StringComparison.Ordinal) || b == "basilisk_heavyhatch" ? raised : place),
                    m => Surface.FromDow1(w.Dow1, m, 1), ("main", "basilisk_barrel_tip"), ("hull", "bone_hull_firing"));
        }
    }
}
