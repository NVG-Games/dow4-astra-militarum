using System;
using System.Collections.Generic;
using System.Globalization;

namespace AstraMilitarum.Import
{
    /// <summary>
    /// The joints of a Dawn of War IV skeleton that converted models use: name, index in the bind matrices of the game's meshes, rest position
    /// in metres (measured on build 7153; the same for all six levels of detail). A model stands at the origin on y = 0 and faces +Z; its right
    /// hand is at +X. The plugin compares the positions with the live mesh before it uses a model, so a patch that changes a skeleton only
    /// brings the stand-in back.
    /// </summary>
    internal sealed class Rig
    {
        public readonly string Name;
        /// <summary>Bind matrices in the game's meshes for this skeleton.</summary>
        public readonly int Bones;
        public readonly Dictionary<string, (int Index, V3 Position)> Joints = new Dictionary<string, (int, V3)>(StringComparer.Ordinal);

        private Rig(string name, int bones, string joints)
        {
            Name = name;
            Bones = bones;
            foreach (string line in joints.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] f = line.Split(' ');
                float N(int i) => float.Parse(f[i], CultureInfo.InvariantCulture);
                Joints[f[0]] = (int.Parse(f[1], CultureInfo.InvariantCulture), new V3(N(2), N(3), N(4)));
            }
        }

        public static readonly Rig Guardsman = new Rig("guardsman", 81, @"
            Hip_JNT 1 0 1.0544 -0.0097; L_leg_JNT 2 -0.1140 1.0004 0.0130; L_knee_JNT 3 -0.1261 0.5004 -0.0040;
            L_ankle_JNT 4 -0.1365 0.0900 -0.0442; L_toe_JNT 5 -0.1365 0.0344 0.0625; R_leg_JNT 7 0.1140 1.0004 0.0130;
            R_knee_JNT 8 0.1261 0.5004 -0.0040; R_ankle_JNT 9 0.1365 0.0900 -0.0442; R_toe_JNT 10 0.1365 0.0344 0.0625;
            spline01_JNT 14 0 1.0916 -0.0097; spline02_JNT 15 0 1.2053 -0.0097; spline03_JNT 16 0 1.3418 -0.0097;
            neck_JNT 17 0 1.5578 -0.0097; head_JNT 18 0 1.6728 -0.0025; L_shoulder_JNT 46 -0.0599 1.5246 0.0008;
            L_arm_JNT 47 -0.2036 1.5246 0.0008; L_elbow_JNT 48 -0.3198 1.2409 -0.0160; L_hand_JNT 49 -0.4136 1.0109 0.0612;
            L_shoulderplate_JNT 70 -0.1881 1.6106 -0.0265; R_shoulder_JNT 21 0.0599 1.5246 0.0008; R_arm_JNT 22 0.2036 1.5246 0.0008;
            R_elbow_JNT 23 0.3198 1.2409 -0.0160; R_hand_JNT 24 0.4136 1.0109 0.0612; R_shoulderplate_JNT 45 0.1881 1.6106 -0.0265;
            att_R_hand 25 0.3303 1.2538 0.4891;");

        public static readonly Rig Commander = new Rig("commander", 130, @"
            Hip_JNT 1 0 1.0544 -0.0097; L_leg_JNT 2 -0.1140 1.0004 0.0130; L_knee_JNT 3 -0.1257 0.5006 -0.0090;
            L_ankle_JNT 4 -0.1365 0.0898 -0.0444; L_toe_JNT 5 -0.1365 0.0344 0.0625; R_leg_JNT 10 0.1140 1.0004 0.0130;
            R_knee_JNT 11 0.1257 0.5006 -0.0090; R_ankle_JNT 12 0.1365 0.0898 -0.0444; R_toe_JNT 13 0.1365 0.0344 0.0625;
            spline01_JNT 58 0 1.0916 -0.0097; spline02_JNT 59 0 1.2053 -0.0097; spline03_JNT 60 0 1.3418 -0.0097;
            neck_JNT 61 0 1.5578 -0.0097; head_JNT 62 0 1.6728 -0.0025; L_shoulder_JNT 90 -0.0599 1.5246 0.0008;
            L_arm_JNT 91 -0.2036 1.5246 0.0008; L_elbow_JNT 92 -0.3198 1.2409 -0.0160; L_hand_JNT 93 -0.4136 1.0109 0.0612;
            L_shoulderplate_JNT 129 -0.1766 1.5881 -0.0274; R_shoulder_JNT 65 0.0599 1.5246 0.0008; R_arm_JNT 66 0.2036 1.5246 0.0008;
            R_elbow_JNT 67 0.3198 1.2409 -0.0160; R_hand_JNT 68 0.4136 1.0109 0.0612; R_shoulderplate_JNT 89 0.1738 1.5873 -0.0303;
            att_L_hand 94 -0.5390 1.5077 -0.3179; skirt_L_03_cv_01_JNT 37 -0.2066 1.0277 -0.0063; skirt_L_03_cv_02_JNT 38 -0.2621 0.7439 -0.0063;
            skirt_L_03_cv_03_JNT 39 -0.2903 0.4899 -0.0063; skirt_L_04_cv_01_JNT 29 -0.1255 1.0277 -0.1168;
            skirt_L_04_cv_02_JNT 30 -0.1614 0.7366 -0.1556; skirt_L_04_cv_03_JNT 31 -0.1768 0.4877 -0.1722;
            skirt_R_03_cv_01_JNT 25 0.2066 1.0277 -0.0063; skirt_R_03_cv_02_JNT 26 0.2621 0.7439 -0.0063;
            skirt_R_03_cv_03_JNT 27 0.2903 0.4899 -0.0063; skirt_R_04_cv_01_JNT 45 0.1255 1.0277 -0.1168;
            skirt_R_04_cv_02_JNT 46 0.1614 0.7366 -0.1556; skirt_R_04_cv_03_JNT 47 0.1768 0.4877 -0.1722;");

        public static readonly Rig RogalDorn = new Rig("rogaldorn", 205, @"
            root_JNT 0 0 2.0003 -0.3268; turret_JNT 3 0 3.7781 0.0723; main_gun_JNT 4 0 4.3719 1.4600;
            oppress_recoil_JNT 5 0.4031 4.4413 3.0491; autocannnon_JNT 6 -0.6176 4.4618 1.9532; hvy_stubber_base_JNT 9 -0.0041 5.3309 -0.9029;
            hvy_stubber_JNT 10 -0.0041 5.6422 -0.9029; L_heavybolter_JNT 1 -3.5844 2.2824 1.3140; R_heavybolter_JNT 197 3.5844 2.2824 1.3140;
            castigator_gatling_JNT 198 -0.5911 2.9026 1.9295; L_front_hvy_stubber_JNT 199 -1.3071 2.3330 3.2192;
            R_front_hvy_stubber_JNT 200 1.3071 2.3330 3.2192; L_wheels_JNT 201 -2.6346 0.7021 -1.1029; R_wheels_JNT 202 2.6346 0.7021 -1.1029;");

        /// <summary>The frame of the guardsman's right hand: the barrel points along its -X.</summary>
        public static readonly M34 GuardsmanRightHand = new M34(new V3(0, 0, -1), new V3(1, 0, 0), new V3(0, -1, 0), new V3(0.3303f, 1.2538f, 0.4891f));
        /// <summary>The frame of the commander's left hand: the blade points along its +Z, the edge along -X.</summary>
        public static readonly M34 CommanderLeftHand = new M34(new V3(0.1457f, 0.3018f, -0.9422f), new V3(-0.8994f, -0.3563f, -0.2532f),
                                                               new V3(-0.4121f, 0.8843f, 0.2195f), new V3(-0.5390f, 1.5077f, -0.3179f));
    }
}
