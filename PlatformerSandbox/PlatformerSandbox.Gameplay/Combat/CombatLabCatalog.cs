using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Gameplay.Combat;

public sealed record CombatFixture
{
    public int Id { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }=1.2;
    public double Height { get; init; }=1.8;
    public CombatProfile Profile { get; init; }=new();
    public AttackDefinition Attack { get; init; }=new(){StartupTicks=27,ActiveTicks=9,RecoveryTicks=27,Reach=1.8,Thickness=1.4,HitScale=.9};
    public bool Scripted { get; init; }
    public double ScriptRange { get; init; }=2.7;
    public int ScriptInterval { get; init; }=90;
}
public sealed record CombatLabDefinition
{
    public CombatProfile Player { get; init; }=new(){Team="Player",MaxHealth=100,HurtScale=.9,ImmunityTicks=45};
    public AttackDefinition PlayerAttack { get; init; }=new();
    public CombatFixture[] Targets { get; init; }=Array.Empty<CombatFixture>();
    public CombatWorld Create(Aabb spawn)
    {
        var world=new CombatWorld();world.Add(1,spawn,Player,PlayerAttack);
        foreach(var target in Targets)world.Add(target.Id,Aabb.FromCenterAndHalfExtents(new(target.X,target.Y),new(target.Width/2,target.Height/2)),target.Profile,target.Attack,target.Scripted,target.ScriptRange,target.ScriptInterval);
        return world;
    }
}
public static class CombatLabCatalog
{
    public static CombatLabDefinition Load(string json,string levelId)
    {
        var options=new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
        var levels=JsonSerializer.Deserialize<Dictionary<string,CombatLabDefinition>>(json,options)??throw new JsonException("Missing combat lab catalog.");
        var level=levels[levelId];level.Create(Aabb.FromCenterAndHalfExtents(new(0,0),new(.4,.8)));return level;
    }
}
