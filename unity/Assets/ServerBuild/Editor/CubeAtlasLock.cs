using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Enforce the same check for manual player builds and ServerBuild. Editor only.
// The independent BodyParts3D viewer has a different strict manifest in ServerBuild.
public sealed class CubeAtlasLock : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (Directory.Exists(Path.Combine(Application.streamingAssetsPath, "anatomy-cube")) ||
            PlayerSettings.applicationIdentifier == "com.triton.zanatomyxr.cube")
            ServerBuild.VerifyCubeAtlas();
    }

    internal static string Digest(string path)
    {
        using var sha = SHA256.Create();
        using var input = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    public static void Verify(string root)
    {
        var approved = new HashSet<string>(StringComparer.Ordinal);
        foreach (string row in Files.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string name = row.Substring(66);
            string path = Path.Combine(root, name);
            if (!approved.Add(name) || !File.Exists(path) || Digest(path) != row.Substring(0, 64))
                throw new InvalidDataException("Unapproved or missing atlas file " + name +
                    ". Restore the frozen Cube export. Do not refresh Z-Anatomy.");
        }

        // The film catalogue can evolve independently. Reject additional atlas banks
        // and raw model imports even if they arrive under a new folder or filename.
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (approved.Contains(name) || name.EndsWith(".meta", StringComparison.Ordinal)) continue;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".chk" || ext == ".blend" || ext == ".obj" || ext == ".fbx" ||
                ext == ".glb" || ext == ".gltf" || ext == ".zip" ||
                name.StartsWith("bodyparts/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected model file " + name);
        }
    }

    // Frozen 7 Aug 2026 Z-Anatomy inputs (ee50ea9f12948538e88a5ec9828036d487a7449d),
    // adapted Cube data and the independent DBCLS comparison. Never regenerate from staging.
    const string Files = @"
f1950277b98a253b2110ae2386cb7db62756b0ba5cafb56daeec79951c6eece3  01-skeletal-system.chk
eb957f948f86b323d5c9a8024961540b3bacd203dab1f63b03a51dbdc1045eef  02-muscular-insertions.chk
148c6d07c0fc891753bc129e610d538c354cdf97a8b69b54c207ad71904a299b  03-joints.chk
7755e6d78dd0fcc36058841aa0f85f7849a5f1f768cb2d9ce2eb7c2191a84a33  04-muscular-system.chk
b285619608756ff5ff9bd8c96b22a4684d362b3b914cdba9bc5378d6a8fefaa6  05-cardiovascular-system.chk
fdb42d10590a5d079a24950d4b290a7a82c90b31c44e52ea271638504960699d  06-lymphoid-organs.chk
3e9b265ac4c657ef90457a8fe22c00dc3e4b0278fd0837b055eee0146b944de5  07-nervous-system-sense-organs.chk
bef35daaee7e720840c54d8b4f7068e8ad80abbab3bd0df533137bf178417cf5  08-visceral-systems.chk
b7bcb5d813d7f226ff6d9552dd98d0e704917de4229ccfb0a2de5f546cd7108f  full-01-skeletal-system.chk
eecf7c930652c753eca74c386e6daa89d6f3ee340d1516a966526b1b2e034f52  full-02-muscular-insertions.chk
68f222e0bd14804939aca3750fe5b1c9680c1f1bd694503e02242b6e5481e717  full-03-joints.chk
48832e6dc86613e52b565240665b346362cb471352e9a2ffcad05546153702a6  full-04-muscular-system.chk
e28fa14f29be745c971c49b76bd02108bb85e25f28762f47540146b9a347009c  full-05-cardiovascular-system.chk
07f1d71133f6bce22e59c36f8e20e43ca075a8f57276c74feb65a9f3e8d95513  full-06-lymphoid-organs.chk
4b44f40957ec5a82ca059cbcb9a4f457e54217c49dc095df373f50a394134544  full-07-nervous-system-sense-organs.chk
58e59ff8104a119dc369fbe9a31afcda59b6be985bf5c1492b0bacf577605d95  full-08-visceral-systems.chk
2bb0659c1f1fc774b445f62a0271ddaea4771cecbcc6936b7231dfb4227d7a4b  lens-skin.chk
fa94b1babc677250e3410f85d623366f64a1717f330f7b1f3319278083aeeb31  mid-01-skeletal-system.chk
3ce6b2c34c0e8e778693d4ee04c9dfa9c53a0e9342621c4099f5011bcc5440c5  mid-02-muscular-insertions.chk
63351248c5f4284ff586bfec651f41178aa998aef98c74c9904232aa57da169d  mid-03-joints.chk
85fbe917029969648d3fc266827c9276c59ce37ce66ce731fda93759fa574810  mid-04-muscular-system.chk
d658b5cae1aa4807c72d5406c3d46dcba07102467c74e565b3d7ceefc3be4be8  mid-05-cardiovascular-system.chk
6355e0f528393cf96d10c55aac9198c2c7e5d97015040e539a366c8ba49ba33e  mid-06-lymphoid-organs.chk
8594b13b5529a94a95ca571363147ed016f0d41a064ac093adb589ded0a438ff  mid-07-nervous-system-sense-organs.chk
5ab5fe84f1c265d9c592ae83193a59a6aca22dcd4e832495efc87a73887d95c2  mid-08-visceral-systems.chk
fdf38a6e39851000a3a78d1ec8c28e50c36eaa3a5802827c0c46e4adf6fb8460  shell-skeleton.chk
ce67b347d55ba21dce3f2b97b75e6b9f4885f41313ced2d9687f1504278d343a  shell-skin.chk
01784e69917e3d1159022ef88d3590ee155069b1e2feefca7f58f20190ee49a8  story-skin.chk
340c6b4b255818e87d1457e5a88254fa2c648664189fd151e29bf3ce44f2c73a  structures.json
a7b1ade8ef94d027473c8bfe476fedcc9640ae725c1569cb73c3c19ea9744f41  names.tsv
e6073b34dbd06998355f5ba87cade1c6449ca096b7e8245e139a14356bf08486  ai-structures.tsv
00153964cfc28f7a5e7f2d456c479bf5ee04611dab223f6a6bce0415fd963376  echo-volume.bin
b181cd119a2e793ef67442e2c5e0e8a43677bf9030b0a5c53f07533444d6b253  imaging-volume.bin
2dcba0df9de883596ee6f354f0061ede6831915e0ecde545252df025209c25c7  bodyparts/NOTICE.txt
005a6d21fc9cced188473533e0f4345c734634fc3d0cb099fde4dea9f2405521  bodyparts/detail.chk
011c9c5f813cb2e701aa662b701263b105342d4be7912d2fb6ec3ed804f057c4  bodyparts/overview.chk
0c2f5a02e87ec27c86b9b4648a3bd02bb9425f3c68b2eb09369eb0ad29539f7a  bodyparts/parts.tsv
2e5f9053ba6394ac0ea8980b6c8c56ae2fbf39fd0dbcf9cd460fde05dee2690a  bodyparts/story-skin.chk
1a35c6eda13b17284d421be9e12ba93b25f0d557c4e4179403a316412f44cc60  bodyparts/lesson.chk
";
}
