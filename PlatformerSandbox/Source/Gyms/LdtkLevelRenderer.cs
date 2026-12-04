using System.Collections.Generic;
using PlatformerSandbox.Foundation.Spatial;
using PlatformerSandbox.Simulation.Collision.Detection;
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using PlatformerSandbox.Foundation.Geometry;
using PlatformerSandbox.Simulation.CharacterMotor;
using PlatformerSandbox.Foundation.Presentation;
using PlatformerSandbox.Foundation.Presentation.Particles;
using PlatformerSandbox.Foundation.Presentation.Lighting;
using PlatformerSandbox.Presentation;
using PlatformerSandbox.Gameplay.Content;
using PlatformerSandbox.Gameplay.GameFlow;
using PlatformerSandbox.Gameplay.World;
using PlatformerSandbox.Gameplay.Presentation;

namespace PlatformerSandbox.Gyms;

/// <summary>
/// Shared camera for LDtk-authored geometry and independent visual layers.
/// BG/Terrain draw before players; FG draws after. Collision debug is a
/// presentation option and never changes authoritative WorldSession state.
/// </summary>
internal static class LdtkLevelRenderer
{
    private static IReadOnlyList<StaticAabbCollider> VisibleColliders(WorldSession world,Camera2DView view)
    {
        var all=world.StaticColliders;
        if(SpatialQueryPolicy.Rendering==SpatialQueryMode.Reference||all is not SpatialColliderSet set) return all;
        // WorldRect rounds screen coordinates; include a two-pixel margin for outlines.
        var bounds=new SpatialBounds(view.Left,view.Bottom,view.Left+view.VisibleWidth,view.Bottom+view.VisibleHeight).Expand(3/view.PixelsPerWorldUnit);
        return set.Query(bounds,SpatialQueryPolicy.Rendering);
    }
    private static Color Shade(Color baseColor, Color light) => new(
        (byte)(baseColor.R * (light.R / 255.0)),
        (byte)(baseColor.G * (light.G / 255.0)),
        (byte)(baseColor.B * (light.B / 255.0)), baseColor.A);

    public static void Draw(SpriteBatch batch, Texture2D pixel, Viewport viewport,
        WorldSession world, LdtkImportedLevel level, bool paused,
        LdtkVisualSceneAssets? visuals = null, bool showCollisionDebug = false,
        bool showDebugHud = true, bool? collisionBackdrop = null,
        LdtkConnectedLevel? connected = null,
        Camera2DView? camera = null,
        LdtkGrayboxAnimator? playerAnimations = null,
        LdtkCharacterSpriteAssets? characterSprites = null,
        Action<ParticleVisualLayer>? drawParticleLayer = null,
        Action<Camera2DView>? composeLighting = null,
        LdtkLightingScene? lightingScene = null,
        Func<string, Color>? lightTint = null,
        Func<LightPoint, Color>? heroTint = null,
        Texture2D? contactShadow = null,
        Action? beginLightingLayer = null,
        Action<Camera2DView, SceneLightingLayer>? composeLightingLayer = null,
        Action? endLightingFrame = null,
        Action<ProductionSurfaceSubmission, ProductionMaterialRegion, Action<SpriteBatch>,
            Action<SpriteBatch>?, Action<SpriteBatch>?, Action<SpriteBatch>?>? drawMaterialSurface = null,
        LdtkLightingScene? animationScene = null,
        Action<Camera2DView>? drawDynamicBodies = null,
        WorldRenderHistory? renderHistory = null,double renderAlpha=1)
    {
        double scale = LdtkLevelImporter.PixelsPerWorldUnit;
        WorldPlayerSnapshot player = world.GetPlayer(1);
        // The optional projection lets the renderer remain usable by existing
        // fixtures while the game host owns the persistent follow controller.
        Camera2DView view = camera ?? Camera2DView.FromFocus(
            player.Bounds.Center, level.WidthPx / scale, level.HeightPx / scale,
            viewport.Width, viewport.Height, scale);
        double cameraLeftPx = view.CameraLeftPx;
        double cameraTopPx = view.CameraTopPx;
        if (lightingScene is not null && beginLightingLayer is not null &&
            composeLightingLayer is not null)
        {
            DrawLayered(batch, pixel, viewport, world, level, paused, visuals,
                showCollisionDebug, showDebugHud, collisionBackdrop, view,
                playerAnimations, characterSprites, drawParticleLayer, lightingScene,
                lightTint, heroTint, contactShadow, beginLightingLayer,
                composeLightingLayer, endLightingFrame, drawMaterialSurface,drawDynamicBodies);
            return;
        }

        // The caller owns the outer SpriteBatch. This hook respects existing
        // BG/terrain/player/FG layering without changing visual content logic.
        void DrawParticleLayer(ParticleVisualLayer layer)
        {
            if (drawParticleLayer is null) return;
            batch.End();
            drawParticleLayer(layer);
            batch.Begin(samplerState: SamplerState.PointClamp);
        }

        Rectangle WorldRect(Aabb box)
        {
            CameraScreenRect rect = view.WorldRect(box);
            return new Rectangle(rect.X, rect.Y, rect.Width, rect.Height);
        }

        bool hasVisuals = visuals is not null && (visuals.Definition.TileCount > 0 ||
            visuals.Scenery.SpriteCount > 0 || (visuals.Terrain?.ArtworkCount ?? 0) > 0);
        bool showSolidBacking = collisionBackdrop ?? visuals?.Terrain?.DrawCollisionBackdrop ?? true;
        batch.Draw(pixel, new Rectangle(0, 0, viewport.Width, viewport.Height),
            hasVisuals ? new Color(15, 22, 35) : new Color(30, 43, 57));
        visuals?.Draw(batch, LdtkVisualPlane.Background,
            cameraLeftPx, cameraTopPx, viewport, lightingScene,
            composeLighting is null ? null : false,
            animationScene: animationScene);
        DrawParticleLayer(ParticleVisualLayer.Background);

        // Graybox fallback makes collision terrain recognizable until actual
        // independent terrain artwork is authored. It is NOT a physics query
        // fed back into the simulator; all effects are presentation-only.
        if (showSolidBacking)
        {
            foreach (var collider in VisibleColliders(world,view))
            {
                if(collider.CollisionShape is { } shape){ShapeDebugRenderer.Draw(batch,pixel,view,shape,new Color(97,119,141),Color.MediumPurple);continue;}
                Rectangle rect = WorldRect(collider.Bounds);
                batch.Draw(pixel, rect, hasVisuals ? new Color(35, 56, 63) :
                    new Color(97, 119, 141));
                if (!hasVisuals)
                    batch.Draw(pixel, new Rectangle(rect.Left, rect.Top,
                        Math.Max(1, rect.Width), 2), new Color(170, 191, 205));
            }
        }
        visuals?.Draw(batch, LdtkVisualPlane.Terrain,
            cameraLeftPx, cameraTopPx, viewport, lightingScene,
            composeLighting is null ? null : false,
            animationScene: animationScene);

        // Moving platforms are authoritative solids. Show their live bounds
        // in this development scene even if the gray collision backing is off.
        foreach (var committedPlatform in world.MovingPlatforms)
        {
            var platform=renderHistory?.Platform(world,committedPlatform,renderAlpha)??committedPlatform;
            if(platform.CollisionShape is { } shape){ShapeDebugRenderer.Draw(batch,pixel,view,shape,new Color(93,163,184),Color.MediumTurquoise);continue;}
            Rectangle rect = WorldRect(platform.Bounds);
            batch.Draw(pixel, rect, new Color(93, 163, 184) * 0.85f);
            batch.Draw(pixel, new Rectangle(rect.Left, rect.Top,
                Math.Max(1, rect.Width), 2), new Color(189, 231, 235));
        }

        void TraversalLine(Vector2D a,Vector2D b,Color color,float thickness=3)
        {
            var p=new Vector2((float)((a.X-view.Left)*view.PixelsPerWorldUnit),(float)(view.ViewportHeight-(a.Y-view.Bottom)*view.PixelsPerWorldUnit));
            var q=new Vector2((float)((b.X-view.Left)*view.PixelsPerWorldUnit),(float)(view.ViewportHeight-(b.Y-view.Bottom)*view.PixelsPerWorldUnit));
            var d=q-p;if(d.LengthSquared()<.01f)return;
            batch.Draw(pixel,p,null,color,(float)Math.Atan2(d.Y,d.X),new Vector2(0,.5f),new Vector2(d.Length(),thickness),SpriteEffects.None,0);
        }
        foreach(var zone in world.MovementLaunchZones)
        {
            if(zone.Kind==MovementLaunchKind.Water)
            {
                var water=WorldRect(zone.Bounds);
                batch.Draw(pixel,water,new Color(30,125,205)*.30f);
                batch.Draw(pixel,new Rectangle(water.Left,water.Top,Math.Max(1,water.Width),2),Color.DeepSkyBlue);
                if(TraversalGeometry.Length(zone.Velocity)>.01)
                {
                    var center=zone.Bounds.Center;var d=zone.Velocity*(.8/TraversalGeometry.Length(zone.Velocity));
                    TraversalLine(center-d,center+d,Color.LightSkyBlue,2);
                    var side=new Vector2D(-d.Y,d.X);
                    TraversalLine(center+d,center+d*.55+side*.3,Color.LightSkyBlue,2);
                    TraversalLine(center+d,center+d*.55-side*.3,Color.LightSkyBlue,2);
                }
                continue;
            }
            if(TraversalGeometry.IsTarget(zone.Kind))
            {
                Color tint=zone.Kind switch{MovementLaunchKind.Ladder=>Color.MediumTurquoise,MovementLaunchKind.ClimbRope=>Color.Gold,MovementLaunchKind.SwingRope=>Color.Gold,MovementLaunchKind.SwingPole=>Color.Orange,MovementLaunchKind.PoleVault=>Color.OrangeRed,MovementLaunchKind.ZipLine=>Color.DeepSkyBlue,_=>Color.MediumPurple};
                var rectTarget=WorldRect(zone.Bounds);
                if(zone.Kind==MovementLaunchKind.PoleVault)
                {
                    var pivot=TraversalGeometry.VaultPivot(zone);
                    var left=TraversalGeometry.VaultEndpoint(zone,true,LdtkLevelImporter.PlayerHeightWorld);
                    var right=TraversalGeometry.VaultEndpoint(zone,false,LdtkLevelImporter.PlayerHeightWorld);
                    var pose=renderHistory?.PlayerBounds(world,player,renderAlpha)??player.Bounds;
                    var tip=player.Advanced.AttachmentId==zone.Id?pose.Center:
                        (Math.Abs(pose.Center.X-left.X)<=Math.Abs(pose.Center.X-right.X)?left:right);
                    TraversalLine(pivot,tip,tint,4);
                    foreach(var marker in new[]{pivot,left,right})
                        batch.Draw(pixel,WorldRect(new Aabb(marker-new Vector2D(.12,.12),marker+new Vector2D(.12,.12))),tint);
                    foreach(var endpoint in new[]{left,right})
                    {
                        var label=WorldRect(new Aabb(endpoint-new Vector2D(.1,.1),endpoint+new Vector2D(.1,.1)));
                        GymDebugText.Draw(batch,pixel,label.Left-32,label.Top-15,"VAULT: INTERACT",tint,1);
                    }
                    continue;
                }
                if(TraversalGeometry.IsSwing(zone.Kind)&&world.GetSegmentedRope(zone.Id) is { } chain)
                {
                    batch.Draw(pixel,rectTarget,tint*.85f);
                    for(int i=1;i<chain.Points.Count;i++)
                    {
                        TraversalLine(chain.Points[i-1],chain.Points[i],tint,3);
                        var node=chain.Points[i];
                        var marker=WorldRect(new Aabb(node-new Vector2D(.065,.065),node+new Vector2D(.065,.065)));
                        batch.Draw(pixel,marker,tint);
                    }
                    if(player.Advanced.AttachmentId==zone.Id)
                    {
                        var grip=chain.Position(player.Advanced.RopeGrip);
                        var marker=WorldRect(new Aabb(grip-new Vector2D(.13,.13),grip+new Vector2D(.13,.13)));
                        batch.Draw(pixel,marker,Color.White);
                    }
                }
                else if(TraversalGeometry.IsClimb(zone.Kind)||zone.Kind==MovementLaunchKind.ZipLine)
                {
                    var path=TraversalGeometry.Path(zone);
                    if(zone.Kind==MovementLaunchKind.Ladder)
                    {
                        var offset=new Vector2D(.22,0);
                        TraversalLine(path.Start-offset,path.End-offset,tint);TraversalLine(path.Start+offset,path.End+offset,tint);
                        for(double y=path.Start.Y;y<=path.End.Y;y+=.4)TraversalLine(new(path.Start.X-.22,y),new(path.Start.X+.22,y),tint,2);
                    }
                    else TraversalLine(path.Start,path.End,tint,3);
                }
                else
                {
                    var a=TraversalGeometry.Anchor(zone);
                    batch.Draw(pixel,rectTarget,tint*.85f);
                    if(player.Advanced.AttachmentId==zone.Id)
                    {
                        var pose=renderHistory?.PlayerBounds(world,player,renderAlpha)??player.Bounds;
                        TraversalLine(a,pose.Center,tint,3);
                    }
                    else if(!TraversalGeometry.IsGrapple(zone.Kind))
                    {
                        var end=a+new Vector2D(0,-zone.Velocity.X);TraversalLine(a,end,tint,3);
                        var handle=WorldRect(new Aabb(end-new Vector2D(.15,.15),end+new Vector2D(.15,.15)));batch.Draw(pixel,handle,tint);
                    }
                }
                GymDebugText.Draw(batch,pixel,rectTarget.Left+3,rectTarget.Top+3,zone.Kind.ToString().ToUpperInvariant()+" "+zone.Id,tint,1);
                continue;
            }
            var rect=WorldRect(zone.BoundsAt(world.WorldTimeSeconds));
            Color color=zone.Kind switch
            {PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.Bounce=>Color.MediumSeaGreen,
             PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.Pogo or PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.PogoSurface=>Color.Gold,
             PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.OneWay=>Color.DeepSkyBlue,
             PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.Wall=>Color.MediumTurquoise,
             PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.WallNoClimb=>Color.Orange, _=>Color.Gray};
            batch.Draw(pixel,rect,color*.24f);
            batch.Draw(pixel,new Rectangle(rect.Left,zone.Kind==PlatformerSandbox.Simulation.CharacterMotor.MovementLaunchKind.OneWay?rect.Top:rect.Bottom-3,Math.Max(1,rect.Width),3),color);
            GymDebugText.Draw(batch,pixel,rect.Left+3,rect.Top+3,zone.Kind.ToString().ToUpperInvariant()+" "+zone.Id,color,1);
        }
        drawDynamicBodies?.Invoke(view);
        if (composeLighting is not null)
        {
            // End the back-wall receiver pass. Light it and then draw sprites
            // that cast shadows ON TOP, so they do not darken their own faces.
            batch.End();
            composeLighting(view);
            batch.Begin(samplerState: SamplerState.PointClamp);
            visuals?.Draw(batch, LdtkVisualPlane.Background,
                cameraLeftPx, cameraTopPx, viewport, lightingScene,
                true, lightTint, contactShadow,
                animationScene: animationScene);
            visuals?.Draw(batch, LdtkVisualPlane.Terrain,
                cameraLeftPx, cameraTopPx, viewport, lightingScene,
                true, lightTint, contactShadow,
                animationScene: animationScene);
        }
        DrawParticleLayer(ParticleVisualLayer.World);

        DrawPlayers(batch, pixel, world, view, playerAnimations, characterSprites,
            showCollisionDebug, heroTint, scale, renderHistory:renderHistory,renderAlpha:renderAlpha);
        DrawParticleLayer(ParticleVisualLayer.Foreground);
        visuals?.Draw(batch, LdtkVisualPlane.Foreground,
            cameraLeftPx, cameraTopPx, viewport, lightingScene,
            null, lightTint, contactShadow,
            animationScene: animationScene);

        // F9 explicitly reveals invisible collision while testing art alignment.
        if (showCollisionDebug)
        {
            foreach (var collider in VisibleColliders(world,view))
            {
                if(collider.CollisionShape is { } shape){ShapeDebugRenderer.Draw(batch,pixel,view,shape,Color.Transparent,Color.Orange,false);continue;}
                Rectangle rect = WorldRect(collider.Bounds);
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Top, rect.Width, 2),
                    new Color(255, 210, 92));
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Bottom - 2, rect.Width, 2),
                    new Color(255, 210, 92));
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Top, 2, rect.Height),
                    new Color(255, 210, 92));
                batch.Draw(pixel, new Rectangle(rect.Right - 2, rect.Top, 2, rect.Height),
                    new Color(255, 210, 92));
            }
        }

        if (showCollisionDebug && connected is not null)
        {
            // Colored interaction-volume outlines make authored routing,
            // checkpoints and wind easy to validate independently of artwork.
            foreach (var trigger in connected.Imported.World.Triggers)
            {
                Rectangle r = WorldRect(trigger.Bounds);
                Color color = connected.Exits.ContainsKey(trigger.Id)
                    ? new Color(255, 185, 82)
                    : connected.Checkpoints.ContainsKey(trigger.Id)
                        ? new Color(93, 230, 165)
                        : new Color(138, 172, 255);
                batch.Draw(pixel, new Rectangle(r.Left, r.Top, Math.Max(1,r.Width), 2), color);
                batch.Draw(pixel, new Rectangle(r.Left, r.Bottom-2, Math.Max(1,r.Width), 2), color);
                batch.Draw(pixel, new Rectangle(r.Left, r.Top, 2, Math.Max(1,r.Height)), color);
                batch.Draw(pixel, new Rectangle(r.Right-2, r.Top, 2, Math.Max(1,r.Height)), color);
            }
        }

        if (showDebugHud)
        {
            batch.Draw(pixel, new Rectangle(14, 40, 610, 137),
                new Color(16, 25, 37) * 0.94f);
            batch.Draw(pixel, new Rectangle(14, 40, 4, 137),
                new Color(245, 203, 113));
            GymDebugText.Draw(batch, pixel, 27, 49,
                hasVisuals ? "LDTK VISUAL / PARALLAX TEST" :
                    "LDTK AUTHORING TEST  (F7 FROM TITLE)", new Color(245, 203, 113), 1);
            GymDebugText.Draw(batch, pixel, 27, 67,
                "LEVEL: " + level.World.LevelId + "  TICK: " + world.WorldTick,
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 85,
                "SOLID: " + level.SolidCellCount + "  COLLIDERS: " + level.ColliderCount +
                "  TILES: " + (visuals?.Definition.TileCount ?? 0) +
                "  SCENERY: " + (visuals?.Scenery.SpriteCount ?? 0) +
                "  PNG ART: " + (visuals?.Terrain?.ArtworkCount ?? 0),
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 103,
                "BG/TERRAIN/FG LAYERS: " + (visuals?.Definition.Layers.Count ?? 0) +
                "  BACKING: " + (showSolidBacking ? "ON" : "OFF") +
                "  OUTLINES: " + (showCollisionDebug ? "ON" : "OFF"),
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 121,
                GameLevelIds.ResetRestartsLevel(level.World.LevelId) ? "A/D SPACE MOVE  R/T RESTART  P PAUSE" : "A/D SPACE MOVE  R RESPAWN  T RELOAD  P PAUSE",
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 139,
                paused ? "PAUSED" : "EDIT LDTK > SAVE > T TO RELOAD LATEST FILE",
                new Color(108, 224, 178), 1);
            GymDebugText.Draw(batch, pixel, 27, 157,
                "CHOOSE ACTIVE SCENES IN SELECT LEVEL MENU",
                new Color(161, 184, 201), 1);
        }
    }


    private static void DrawLayered(SpriteBatch batch, Texture2D pixel, Viewport viewport,
        WorldSession world, LdtkImportedLevel level, bool paused,
        LdtkVisualSceneAssets? visuals, bool showCollisionDebug, bool showDebugHud,
        bool? collisionBackdrop, Camera2DView view,
        LdtkGrayboxAnimator? playerAnimations, LdtkCharacterSpriteAssets? characterSprites,
        Action<ParticleVisualLayer>? drawParticleLayer, LdtkLightingScene scene,
        Func<string, Color>? lightTint, Func<LightPoint, Color>? heroTint,
        Texture2D? contactShadow, Action beginLayer,
        Action<Camera2DView, SceneLightingLayer> composeLayer, Action? endFrame,
        Action<ProductionSurfaceSubmission, ProductionMaterialRegion, Action<SpriteBatch>,
            Action<SpriteBatch>?, Action<SpriteBatch>?, Action<SpriteBatch>?>? drawMaterialSurface,
        Action<Camera2DView>? drawDynamicBodies)
    {
        double scale = LdtkLevelImporter.PixelsPerWorldUnit;
        bool showBacking = collisionBackdrop ?? visuals?.Terrain?.DrawCollisionBackdrop ?? true;
        bool hasVisuals = visuals is not null && (visuals.Definition.TileCount > 0 ||
            visuals.Scenery.SpriteCount > 0 || (visuals.Terrain?.ArtworkCount ?? 0) > 0);
        bool backgroundParticlesDrawn = false;
        bool worldParticlesDrawn = false;
        bool foregroundParticlesDrawn = false;
        bool backdropDrawn = false;
        bool dynamicBodiesDrawn = false;

        void Particles(ParticleVisualLayer layer)
        {
            if (drawParticleLayer is null) return;
            batch.End();
            drawParticleLayer(layer);
            batch.Begin(samplerState: SamplerState.PointClamp);
        }
        void DrawAssets(SceneLightingLayer layer, bool? post)
        {
            LdtkVisualPlane plane = layer.Group switch
            {
                RenderLayerGroup.Background => LdtkVisualPlane.Background,
                RenderLayerGroup.Gameplay => LdtkVisualPlane.Terrain,
                _ => LdtkVisualPlane.Foreground
            };
            // Existing LDtk and per-sprite parallax are unchanged at factor 1.
            // Receiver-pass pixels must be raw albedo: lighting is multiplied
            // once during ComposeLayer. Independent/front-facing sprites are
            // shaded only in the post pass (important for lit shadow casters).
            visuals?.Draw(batch, plane, view.CameraLeftPx, view.CameraTopPx, viewport,
                scene, post, post == true ? lightTint : null,
                post == true ? contactShadow : null, layer.Id, layer.ParallaxMultiplier,
                post == true ? drawMaterialSurface : null);
        }
        void DrawTerrain()
        {
            if (showBacking)
            {
                foreach (var collider in VisibleColliders(world,view))
                {
                    if(collider.CollisionShape is { } shape){ShapeDebugRenderer.Draw(batch,pixel,view,shape,new Color(97,119,141),Color.MediumPurple);continue;}
                    CameraScreenRect c = view.WorldRect(collider.Bounds);
                    Rectangle rect = new(c.X, c.Y, c.Width, c.Height);
                    batch.Draw(pixel, rect, hasVisuals ? new Color(35, 56, 63) : new Color(97, 119, 141));
                    if (!hasVisuals)
                        batch.Draw(pixel, new Rectangle(rect.Left, rect.Top,
                            Math.Max(1, rect.Width), 2), new Color(170, 191, 205));
                }
            }
            foreach (var platform in world.MovingPlatforms)
            {
                if(platform.CollisionShape is { } shape){ShapeDebugRenderer.Draw(batch,pixel,view,shape,new Color(93,163,184),Color.MediumTurquoise);continue;}
                CameraScreenRect c = view.WorldRect(platform.Bounds);
                Rectangle rect = new(c.X, c.Y, c.Width, c.Height);
                batch.Draw(pixel, rect, new Color(93, 163, 184) * .85f);
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Top,
                    Math.Max(1, rect.Width), 2), new Color(189, 231, 235));
            }
            if(!dynamicBodiesDrawn){ drawDynamicBodies?.Invoke(view);dynamicBodiesDrawn=true; }
        }

        foreach (SceneLightingLayer layer in scene.Layers.Layers)
        {
            if (!layer.Visible) continue;
            if (layer.Group == RenderLayerGroup.Gameplay && !backgroundParticlesDrawn)
            {
                Particles(ParticleVisualLayer.Background);
                backgroundParticlesDrawn = true;
            }
            if (layer.Group == RenderLayerGroup.Foreground && !foregroundParticlesDrawn)
            {
                Particles(ParticleVisualLayer.Foreground);
                foregroundParticlesDrawn = true;
            }
            bool drawBackdrop = layer.Group == RenderLayerGroup.Background && !backdropDrawn;
            if (drawBackdrop) backdropDrawn = true;
            bool gameplay = layer.Group == RenderLayerGroup.Gameplay;
            if (!drawBackdrop && !gameplay &&
                (visuals is null || !(PlatformerSandbox.Foundation.Performance.EnginePerformanceOptions.VisibleLayers
                    ? visuals.HasVisibleLayerContent(scene, layer, view.CameraLeftPx, view.CameraTopPx, viewport)
                    : visuals.HasLayerContent(scene, layer.Id)))) continue;
            if (layer.Mode == RenderLayerLightingMode.Unlit)
            {
                if (drawBackdrop)
                    batch.Draw(pixel, new Rectangle(0, 0, viewport.Width, viewport.Height),
                        hasVisuals ? new Color(15, 22, 35) : new Color(30, 43, 57));
                // On an unlit layer, tile artwork remains full-bright, while
                // explicit Lit/Silhouette object overrides still run through
                // their independent post-pass tints.
                DrawAssets(layer, true);
                if (gameplay) DrawTerrain();
            }
            else
            {
                batch.End();
                beginLayer();
                batch.Begin(samplerState: SamplerState.PointClamp);
                if (drawBackdrop)
                    batch.Draw(pixel, new Rectangle(0, 0, viewport.Width, viewport.Height),
                        hasVisuals ? new Color(15, 22, 35) : new Color(30, 43, 57));
                DrawAssets(layer, false);
                if (gameplay) DrawTerrain();
                batch.End();
                composeLayer(view, layer);
                batch.Begin(samplerState: SamplerState.PointClamp);
                DrawAssets(layer, true);
            }
            if (gameplay)
            {
                if (!worldParticlesDrawn)
                {
                    Particles(ParticleVisualLayer.World);
                    worldParticlesDrawn = true;
                }
                DrawPlayers(batch, pixel, world, view, playerAnimations, characterSprites,
                    showCollisionDebug, heroTint, scale, layer, drawMaterialSurface);
            }
        }
        if (!backgroundParticlesDrawn) Particles(ParticleVisualLayer.Background);
        if (!worldParticlesDrawn) Particles(ParticleVisualLayer.World);
        if (!foregroundParticlesDrawn) Particles(ParticleVisualLayer.Foreground);
        // Debug collision outlines remain unlit and never enter the shadow map.
        if (showCollisionDebug)
            foreach (var collider in VisibleColliders(world,view))
            {
                if(collider.CollisionShape is { } shape){ShapeDebugRenderer.Draw(batch,pixel,view,shape,Color.Transparent,Color.Orange,false);continue;}
                CameraScreenRect c = view.WorldRect(collider.Bounds);
                Rectangle r = new(c.X, c.Y, c.Width, c.Height);
                batch.Draw(pixel, new Rectangle(r.Left, r.Top, Math.Max(1, r.Width), 2), Color.Orange);
                batch.Draw(pixel, new Rectangle(r.Left, r.Bottom - 2, Math.Max(1, r.Width), 2), Color.Orange);
                batch.Draw(pixel, new Rectangle(r.Left, r.Top, 2, Math.Max(1, r.Height)), Color.Orange);
                batch.Draw(pixel, new Rectangle(r.Right - 2, r.Top, 2, Math.Max(1, r.Height)), Color.Orange);
            }
        batch.End();
        endFrame?.Invoke();
        batch.Begin(samplerState: SamplerState.PointClamp);
        if (showDebugHud)
        {
            batch.Draw(pixel, new Rectangle(14, 40, 610, 137),
                new Color(16, 25, 37) * .94f);
            GymDebugText.Draw(batch, pixel, 27, 49,
                "L02 SCENE LAYERS / LIGHTING", new Color(245, 203, 113), 1);
            GymDebugText.Draw(batch, pixel, 27, 67,
                "LEVEL: " + level.World.LevelId + " TICK: " + world.WorldTick,
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 85,
                "LAYERS: " + scene.Layers.Layers.Count + " COLLIDERS: " + level.ColliderCount +
                " TILES: " + (visuals?.Definition.TileCount ?? 0),
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 103,
                "COLLISION: " + (showCollisionDebug ? "ON" : "OFF") +
                "  BACKING: " + (showBacking ? "ON" : "OFF"),
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 121,
                GameLevelIds.ResetRestartsLevel(level.World.LevelId) ? "A/D SPACE MOVE  R/T RESTART  P PAUSE" : "A/D SPACE MOVE  R RESPAWN  T RELOAD  P PAUSE",
                new Color(209, 220, 235), 1);
            GymDebugText.Draw(batch, pixel, 27, 139,
                paused ? "PAUSED" : "EDIT LDTK > SAVE > T TO RELOAD",
                new Color(108, 224, 178), 1);
        }
    }

    private static void DrawPlayers(SpriteBatch batch, Texture2D pixel, WorldSession world,
        Camera2DView view, LdtkGrayboxAnimator? playerAnimations,
        LdtkCharacterSpriteAssets? characterSprites, bool showCollisionDebug,
        Func<LightPoint, Color>? heroTint, double scale, SceneLightingLayer? layer = null,
        Action<ProductionSurfaceSubmission, ProductionMaterialRegion, Action<SpriteBatch>,
            Action<SpriteBatch>?, Action<SpriteBatch>?, Action<SpriteBatch>?>? drawMaterial = null,
        WorldRenderHistory? renderHistory=null,double renderAlpha=1)
    {
        foreach (WorldPlayerSnapshot entity in world.Snapshot().Players)
        {
            if(entity.IsDead) continue;
            var renderBounds=renderHistory?.PlayerBounds(world,entity,renderAlpha)??entity.Bounds;
            CameraScreenRect screen = view.WorldRect(renderBounds);
            Rectangle rect = new(screen.X, screen.Y, screen.Width, screen.Height);
            // Existing graybox stays collider-aligned. Animation is cosmetic:
            // a small face/foot cue shows frame and facing without changing
            // player bounds or introducing authored art requirements.
            LdtkGrayboxPose pose = playerAnimations?.GetPose(entity.PlayerId)
                ?? new LdtkGrayboxPose("Idle", 0, 1);
            Color body = pose.Clip switch
            {
                "Dash" => new Color(243, 204, 104),
                "Rising" => new Color(117, 198, 246),
                "Falling" => new Color(127, 176, 230),
                _ => new Color(68, 214, 177)
            };
            bool atlas = characterSprites is not null && playerAnimations is not null;
            var center = new LightPoint(renderBounds.Center.X, renderBounds.Center.Y);
            void DrawBody(SpriteBatch sb, Color tint)
            {
                if (atlas)
                {
                    characterSprites!.Draw(sb, rect, pose, Shade(entity.PlayerId == 1
                        ? Color.White : new Color(228, 204, 255), tint));
                    return;
                }
                sb.Draw(pixel, rect, Shade(body, tint));
                sb.Draw(pixel, new Rectangle(rect.Left, rect.Top, Math.Max(1, rect.Width), 2), tint);
                if (playerAnimations is not null)
                {
                    int eyeSize = Math.Max(2, (int)Math.Round(3 * scale / 32.0));
                    int eyeX = pose.Facing >= 0 ? rect.Right - eyeSize - 4 : rect.Left + 4;
                    int eyeY = rect.Top + Math.Max(4, rect.Height / 4);
                    if (pose.Clip != "Idle" || pose.Frame != 1)
                        sb.Draw(pixel, new Rectangle(eyeX, eyeY, eyeSize, eyeSize), Shade(new Color(20,43,56),tint));
                    if (pose.Clip is "Run" or "Dash")
                    {
                        int footX = rect.Left + ((pose.Frame % 2 == 0) ? 4 : rect.Width - 7);
                        sb.Draw(pixel, new Rectangle(footX, rect.Bottom - 4, 3, 3), Shade(new Color(16,61,69),tint));
                    }
                }
            }
            if (drawMaterial is not null && layer?.Mode == RenderLayerLightingMode.Lit)
            {
                Rectangle bounds = atlas ? characterSprites!.Destination(rect) : rect;
                var region = ProductionMaterialRegionPlanner.ForSprite(bounds.X, bounds.Y,
                    bounds.Width, bounds.Height, 0, 0, 0, view.ViewportWidth, view.ViewportHeight);
                var surface = SpatialSurfaceLighting.RuntimeSprite("player_" + entity.PlayerId,
                    layer, LightChannel.Hero, center);
                batch.End();
                drawMaterial(surface, region, sb => DrawBody(sb, Color.White), null, null, null);
                batch.Begin(samplerState: SamplerState.PointClamp);
            }
            else DrawBody(batch, heroTint?.Invoke(center) ?? Color.White);
            if (atlas && showCollisionDebug)
            {
                var exact=view.WorldRect(entity.Bounds);rect=new Rectangle(exact.X,exact.Y,exact.Width,exact.Height);
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Top, Math.Max(1,rect.Width),1), Color.Orange);
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Bottom-1, Math.Max(1,rect.Width),1), Color.Orange);
                batch.Draw(pixel, new Rectangle(rect.Left, rect.Top,1,Math.Max(1,rect.Height)), Color.Orange);
                batch.Draw(pixel, new Rectangle(rect.Right-1, rect.Top,1,Math.Max(1,rect.Height)), Color.Orange);
            }
            GymDebugText.Draw(batch, pixel, rect.Left + 4, rect.Top + 5,
                entity.PlayerId.ToString(), new Color(18, 23, 35));
        }
    }

}
