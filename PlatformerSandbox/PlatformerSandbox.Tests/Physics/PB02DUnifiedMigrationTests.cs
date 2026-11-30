using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.Physics;
using PlatformerSandbox.Simulation.Collision.Detection;

namespace PlatformerSandbox.Tests.Physics;

public sealed class PB02DUnifiedMigrationTests
{
    private static DynamicBodyWorld World()=>new(Array.Empty<StaticAabbCollider>(),
        new PhysicsMaterialCatalog(new[]{new PhysicsMaterial("Default",0,0,0,1,0)}));
    private static PhysicalBodyDefinition Def(int id)=>new(new(PhysicalBodyKind.Dynamic,id),new(.5,.5),"Default",1);
    private static DynamicBodySettings Locked()=>new(){GravityScale=0,Filter=BodyCollisionFilter.DynamicCharacterSolid};
    private static DynamicBodySettings Disk()=>new(){GravityScale=0,RotationEnabled=true,ShapeKind=RotatedShapeKind.Circle,
        Filter=new(BodyCollisionLayer.AngularDynamic,BodyCollisionLayer.AngularDynamic|BodyCollisionLayer.Terrain)};
    [Fact]
    public void MigratedLegacyCrateAndDiskShareContactsAndKeepTheirDegreesOfFreedom()
    {
        var w=World(); w.Add(Def(1),Locked(),new(-2,0),new(5,0));w.Add(Def(2),Disk(),new(0,0));
        Assert.True(w.TryEnableUnifiedContactDomain(out var reason),reason);
        Assert.True(w.UnifiedContactDomainEnabled);Assert.True(DynamicBodyWorld.CharacterSolid(w.Get(1)));
        Assert.True(w.Get(1).Settings.AngularContacts);
        for(int i=0;i<45;i++)w.Advance(1d/60,0);
        Assert.Equal(2.5,w.Get(1).Velocity.X,8);Assert.Equal(2.5,w.Get(2).Velocity.X,8);
        Assert.Equal(default(AngularMotion),w.Get(1).Angular);
        Assert.True(RotatedCollision.Query(w.Get(1).Shape,w.Get(2).Shape).Separation>=-1e-5);
    }
    [Fact]
    public void NewlyOverlappingPairRejectsMigrationWithoutChangingAnyState()
    {
        var w=World();w.Add(Def(1),Locked(),new(0,0));w.Add(Def(2),Disk(),new(.25,0));
        var before=w.Bodies.ToArray();Assert.False(w.TryEnableUnifiedContactDomain(out var reason));
        Assert.Contains("overlap",reason);Assert.False(w.UnifiedContactDomainEnabled);
        Assert.Equal(before,w.Bodies.ToArray());
    }
    [Fact]
    public void SubsequentAddsAndConfigurationCannotReintroduceSolidLegacyLane()
    {
        var w=World();Assert.True(w.TryEnableUnifiedContactDomain(out _));
        w.Add(Def(1),Locked(),new(0,0));w.Add(Def(2),new DynamicBodySettings{RotationEnabled=true,Filter=new(BodyCollisionLayer.Dynamic,BodyCollisionLayer.None)},new(3,0));
        Assert.True(w.Get(1).Settings.AngularContacts);Assert.False(w.Get(2).Settings.AngularContacts);
        w.Configure(1,"Default",1,Locked());Assert.True(w.Get(1).Settings.AngularContacts);
        Assert.True(DynamicBodyWorld.CharacterSolid(w.Get(1)));Assert.True(w.TryEnableUnifiedContactDomain(out _));
    }
    [Fact]
    public void ExplicitPairExclusionSurvivesMigration()
    {
        var w=World();w.Add(Def(1),Locked(),new(0,0));w.Add(Def(2),Disk(),new(.25,0));
        w.SetBodyPairExcluded(1,2,true);Assert.True(w.TryEnableUnifiedContactDomain(out var reason),reason);
        Assert.True(w.IsBodyPairExcluded(1,2));
    }
}
