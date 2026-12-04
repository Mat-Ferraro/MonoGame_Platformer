using System;
using System.Collections.Generic;
using System.Linq;
using PlatformerSandbox.Gameplay.World;

namespace PlatformerSandbox.Gameplay.Combat;

/// <summary>Consumes a successful physics commit exactly once. Combat deaths enter the existing
/// world lifecycle on the following tick; no combat code edits the movement motor.</summary>
public static class WorldCombatAdapter
{
    public static IReadOnlyList<CombatEvent> Advance(WorldSession world,WorldStepResult committed,CombatInput input,double heal=0)
    {
        var combat=world.Combat;
        if(combat is null)return Array.Empty<CombatEvent>();
        if(committed.WorldTick!=world.WorldTick||committed.WorldTick!=combat.Tick+1)throw new InvalidOperationException("Combat requires the next committed world tick.");
        var player=world.GetPlayer(1);
        if(committed.Events.Any(e=>e.PlayerId==1&&e.Kind==WorldGameplayEventKind.PlayerRespawned))combat.ResetLife(1,player.Bounds);
        else if(player.IsDead)combat.Disable(1);
        combat.SetBounds(1,player.Bounds);
        var blockers=world.StaticColliders.Where(c=>!c.IsShapeOnly).Select(c=>c.Bounds).Concat(world.MovingPlatforms.Where(p=>p.CollisionShape is null).Select(p=>p.Bounds)).ToArray();
        combat.Step(new Dictionary<int,CombatInput>{{1,input}},blockers,heal>0?new Dictionary<int,double>{{1,heal}}:null);
        if(!player.IsDead&&combat.Get(1).Health<=0)world.RequestPlayerDeath(1);
        return combat.Events.ToArray();
    }
}
