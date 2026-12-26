using System.Collections.Generic;
using BepInEx;
using Mono.Cecil;
using MoreBotsAPI;

namespace Ghosts.Prepatch;

public static class GhostTypePatch
{
    public static IEnumerable<string> TargetDLLs { get; } = new[] { "Assembly-CSharp.dll" };

    public static void Patch(ref AssemblyDefinition assembly)
    {
        Register(assembly, 961058, "bossKeegan", "GHOST", true);
        Register(assembly, 961059, "followerElias", "Ghost", false);
        Register(assembly, 961060, "followerMerrick", "Ghost", false);
        Register(assembly, 961061, "followerHesh", "Ghost", false);
        Register(assembly, 961062, "followerLogan", "Ghost", false);
        Register(assembly, 961063, "followerKick", "Ghost", false);
        Register(assembly, 961064, "followerAlex", "Ghost", false);
        CustomWildSpawnTypeManager.AddSuitableGroup(new List<int> { 961058, 961059, 961060, 961061, 961062, 961063, 961064 });
    }

    private static void Register(AssemblyDefinition assembly, int value, string name, string label, bool isBoss)
    {
        const int raiderBrain = 9; // pmcBot
        var type = new CustomWildSpawnType(value, name, label, raiderBrain, isBoss, !isBoss, false);
        type.SetCountAsBossForStatistics(isBoss);
        type.SetShouldUseFenceNoBossAttack(false, false);
        type.SetExcludedDifficulties(new List<int> { 0, 2, 3 }); // normal only
        type.SetSAINSettings(new SAINSettings(type.WildSpawnTypeValue)
        {
            Name = $"Ghost {name}",
            Description = "Ghosts.",
            Section = label,
            BaseBrain = "PMC",
            BrainsToApply = new List<string> { "PMC" },
        });
        CustomWildSpawnTypeManager.RegisterWildSpawnType(type, assembly);
    }
}

[BepInDependency("com.morebotsapiprepatch.tacticaltoaster", BepInDependency.DependencyFlags.HardDependency)]
[BepInPlugin("com.louies.ghosts", "Ghosts", "1.0.0")]
public sealed class Plugin : BaseUnityPlugin { }
