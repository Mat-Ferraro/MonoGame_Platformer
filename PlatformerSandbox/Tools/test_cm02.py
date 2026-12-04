"""Authored CM02 fixture and configuration preflight; not a gameplay runtime test."""
import json, pathlib, unittest
ROOT=pathlib.Path(__file__).resolve().parents[1]
LEVELS=ROOT/'Content'/'Levels'
PHYSICS=ROOT/'Content'/'Physics'
class CM02Content(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.projects=[json.loads(p.read_text(encoding='utf-8')) for p in sorted(LEVELS.glob('CM02_*.ldtk'))]
        cls.levels={p['levels'][0]['identifier']:p['levels'][0] for p in cls.projects}
    def test_thirty_one_standalone_levels(self):
        expected={'CM02_'+x+'_LAB' for x in ('GROUND_MOVEMENT','POSTURE','ROLL_SLIDE','JUMPING','DASH','AERIAL_MOVEMENT','LAUNCH_BOUNCE','WALL_SLIDE_CLING','WALL_JUMP','WALL_CLIMBING','LEDGE_MANTLE','ONE_WAY_PLATFORM','WALL_CHALLENGE','LADDER','ROPE_CLIMB','ROPE_SWING','POLE_SWING','POLE_VAULT','GRAPPLE','ZIP_LINE','ATTACHMENT_CHALLENGE','SWIMMING','DIVING','WATER_CURRENTS','WATER_TRANSITIONS','AQUATIC_CHALLENGE','MOVEMENT_FORGIVENESS','ATTACHMENT_FORGIVENESS','MOMENTUM_TRANSITIONS','ADVANCED_TRAVERSAL','ENGINE_INTEGRATION')}
        self.assertEqual(set(self.levels),expected)
        self.assertEqual(len(self.projects),31)
        for p in self.projects:self.assertEqual(len(p['levels']),1)
    def test_water_authoring_and_clear_spawn(self):
        for name in ('SWIMMING','DIVING','WATER_CURRENTS','WATER_TRANSITIONS','AQUATIC_CHALLENGE'):
            l=self.levels['CM02_'+name+'_LAB']
            es=[e for layer in l['layerInstances'] for e in layer['entityInstances']]
            water=[e for e in es if e['__identifier']=='WaterVolume']
            self.assertTrue(water)
            g=next(layer for layer in l['layerInstances'] if layer['__identifier']=='Collisions')
            for e in water:
                f={v['__identifier']:v['__value'] for v in e['fieldInstances']}
                self.assertTrue(0<f['SwimMaxSpeed']<=30)
                self.assertTrue(0<f['SwimAcceleration']<=100)
                self.assertTrue(0<=f['LinearDrag']<=30)
                x,y=e['px'];self.assertGreater(e['height'],32)
                self.assertTrue(0<=x<x+e['width']<=l['pxWid'])
                self.assertTrue(0<=y<y+e['height']<=l['pxHei'])
            spawn=next(e for e in es if e['__identifier']=='PlayerSpawn')
            x,y=spawn['px'];bottom=y+spawn['height'];cx=x+spawn['width']/2
            for row in range(g['__cHei']):
                for col in range(g['__cWid']):
                    if g['intGridCsv'][row*g['__cWid']+col]:
                        self.assertFalse(cx-12.8<(col+1)*32 and cx+12.8>col*32 and bottom-51.2<(row+1)*32 and bottom>row*32,(name,row,col))
        d=json.loads((PHYSICS/'DynamicBodies.json').read_text())
        self.assertEqual(len(d['Levels']['CM02_AQUATIC_CHALLENGE_LAB']),2)
    def test_forgiveness_levels_and_integrated_fixture(self):
        for name in ('MOVEMENT_FORGIVENESS','ATTACHMENT_FORGIVENESS','MOMENTUM_TRANSITIONS','ADVANCED_TRAVERSAL','ENGINE_INTEGRATION'):
            level=self.levels['CM02_'+name+'_LAB']
            entities=[e for layer in level['layerInstances'] for e in layer['entityInstances']]
            spawn=next(e for e in entities if e['__identifier']=='PlayerSpawn')
            g=next(layer for layer in level['layerInstances'] if layer['__identifier']=='Collisions')
            cx=spawn['px'][0]+spawn['width']/2;bottom=spawn['px'][1]+spawn['height']
            for row in range(g['__cHei']):
                for col in range(g['__cWid']):
                    if g['intGridCsv'][row*g['__cWid']+col]:
                        self.assertFalse(cx-12.8<(col+1)*32 and cx+12.8>col*32 and bottom-51.2<(row+1)*32 and bottom>row*32,(name,row,col))
            if name in ('MOMENTUM_TRANSITIONS','ADVANCED_TRAVERSAL','ENGINE_INTEGRATION'):
                self.assertTrue(any(e['__identifier']=='WaterVolume' for e in entities))
                self.assertTrue(any(e['__identifier']=='MovingPlatform' for e in entities))
        settings=json.loads((PHYSICS/'CM02Movement.json').read_text())
        self.assertEqual(settings['DashBufferTicks'],6);self.assertEqual(settings['GrabBufferTicks'],9)
        self.assertEqual(settings['CeilingCorrectionWidthFraction'],.15)
        bodies=json.loads((PHYSICS/'DynamicBodies.json').read_text())['Levels']
        self.assertEqual(bodies['CM02_ENGINE_INTEGRATION_LAB'],bodies['ENGINE_INTEGRATION_LAB'])
    def test_grid_dimensions(self):
        for level in self.levels.values():
            for layer in level['layerInstances']:
                if layer['__identifier']=='Collisions':
                    self.assertEqual(len(layer['intGridCsv']),layer['__cWid']*layer['__cHei'])
                    self.assertTrue(any(layer['intGridCsv']))
                    self.assertEqual(layer['__cWid']*layer['__gridSize'],level['pxWid'])
                    self.assertEqual(layer['__cHei']*layer['__gridSize'],level['pxHei'])
    def test_authored_entities_have_metadata(self):
        for project in self.projects:
            defs={e['identifier']:e for e in project['defs']['entities']}
            for layer in project['levels'][0]['layerInstances']:
                for entity in layer['entityInstances']:
                    definition=defs[entity['__identifier']]
                    self.assertEqual(entity['defUid'],definition['uid'])
                    fields={f['identifier']:f['uid'] for f in definition['fieldDefs']}
                    for f in entity['fieldInstances']:self.assertEqual(f['defUid'],fields[f['__identifier']])
    def test_each_level_has_spawn(self):
        for level in self.levels.values():
            self.assertTrue(any(e['__identifier']=='PlayerSpawn' for l in level['layerInstances'] for e in l['entityInstances']))
    def test_launch_kinds(self):
        zones=[{f['__identifier']:f['__value'] for f in e['fieldInstances']} for l in self.levels['CM02_LAUNCH_BOUNCE_LAB']['layerInstances'] for e in l['entityInstances'] if e['__identifier']=='MovementLaunch']
        self.assertEqual({z['Kind'] for z in zones},{'Bounce','Pogo','PogoSurface'})
        self.assertEqual(len({z['TriggerId'] for z in zones}),len(zones))
        self.assertTrue(any(z['LaunchX']!=0 for z in zones if z['Kind']=='Bounce'))
    def test_one_way_geometry_is_not_solid_intgrid(self):
        p=self.levels['CM02_ONE_WAY_PLATFORM_LAB'];g=next(l for l in p['layerInstances'] if l['__identifier']=='Collisions')
        zones=[e for l in p['layerInstances'] for e in l['entityInstances'] if e['__identifier']=='MovementLaunch']
        self.assertEqual(len(zones),5)
        offsets=[]
        for e in zones:
            v={f['__identifier']:f['__value'] for f in e['fieldInstances']};self.assertEqual(v['Kind'],'OneWay');offsets.append((v['LaunchX'],v['LaunchY']))
            x,y=e['px'];w,h=e['width'],e['height']
            for xx in range(x//32,(x+w-1)//32+1):
                for yy in range(y//32,(y+h-1)//32+1):self.assertEqual(g['intGridCsv'][yy*g['__cWid']+xx],0)
        self.assertIn((5,0),offsets);self.assertIn((0,4),offsets)
    def test_wall_regions_and_bash_removal(self):
        kinds={f['__value'] for l in self.levels.values() for layer in l['layerInstances'] for e in layer['entityInstances'] for f in e['fieldInstances'] if f['__identifier']=='Kind' and e['__identifier']=='MovementLaunch'}
        self.assertNotIn('Bash',kinds);self.assertTrue({'Wall','WallNoClimb','WallSlideOnly','OneWay','PogoSurface'}<=kinds)
    def test_attachment_targets_and_clear_anchor_positions(self):
        expected={'LADDER':{'Ladder'},'ROPE_CLIMB':{'ClimbRope'},'ROPE_SWING':{'SwingRope'},'POLE_SWING':{'SwingPole'},'POLE_VAULT':{'PoleVault','Ladder'},'GRAPPLE':{'GrapplePull','GrappleSwing'},'ZIP_LINE':{'ZipLine'},'ATTACHMENT_CHALLENGE':{'Ladder','ClimbRope','SwingRope','SwingPole','PoleVault','GrappleSwing','ZipLine'}}
        for name,kinds in expected.items():
            level=self.levels['CM02_'+name+'_LAB'];grid=next(l for l in level['layerInstances'] if l['__identifier']=='Collisions');actual=set()
            for layer in level['layerInstances']:
                for e in layer['entityInstances']:
                    if e['__identifier']!='MovementLaunch':continue
                    fields={f['__identifier']:f['__value'] for f in e['fieldInstances']};kind=fields['Kind'];actual.add(kind)
                    if kind in ('SwingRope','SwingPole','GrapplePull','GrappleSwing'):
                        self.assertTrue(1<=fields['LaunchX']<=30)
                        x=e['px'][0]+e['width']/2;y=e['px'][1]+e['height']/2
                        self.assertEqual(grid['intGridCsv'][int(y//32)*grid['__cWid']+int(x//32)],0)
                        if kind in ('SwingRope','SwingPole'):
                            y+=fields['LaunchX']*32
                            self.assertTrue(y<level['pxHei']-64)
                            self.assertEqual(grid['intGridCsv'][int(y//32)*grid['__cWid']+int(x//32)],0)
            self.assertTrue(kinds<=actual,(name,kinds,actual))
    def test_segmented_rope_grab_access_and_shared_climb_settings(self):
        s=json.loads((PHYSICS/'CM02Movement.json').read_text())
        self.assertTrue(s['LadderEnabled']);self.assertGreater(s['LadderSpeed'],0)
        self.assertEqual(s['SwingPumpAcceleration'],24);self.assertNotIn('RopePumpAcceleration',s)
        self.assertNotIn('RopeClimbEnabled',s);self.assertNotIn('RopeClimbSpeed',s)
        level=self.levels['CM02_ROPE_SWING_LAB'];g=next(l for l in level['layerInstances'] if l['__identifier']=='Collisions')
        w,h=g['__cWid'],g['__cHei'];cells=g['intGridCsv']
        # A raised approach near rope 8802 reaches the middle of the rope.
        self.assertTrue(cells[(h-1-5)*w+17]);self.assertFalse(cells[(h-1-6)*w+17])
        self.assertFalse(cells[(h-1-5)*w+20])
    def test_scripted_vault_routes_and_deck_clearance(self):
        import math
        for name,count in [('CM02_POLE_VAULT_LAB',2),('CM02_ATTACHMENT_CHALLENGE_LAB',1)]:
            level=self.levels[name];g=next(l for l in level['layerInstances'] if l['__identifier']=='Collisions')
            w,h=g['__cWid'],g['__cHei'];cells=g['intGridCsv']
            def solid(x,y):
                return bool(cells[(h-1-math.floor(y))*w+math.floor(x)])
            vaults=[]
            for layer in level['layerInstances']:
                for e in layer['entityInstances']:
                    f={v['__identifier']:v['__value'] for v in e['fieldInstances']}
                    if f.get('Kind')!='PoleVault':continue
                    self.assertEqual(f['SwingSegments'],0);self.assertEqual(f['SwingReturn'],0)
                    self.assertTrue(.5<=f['LaunchX']<=5);self.assertTrue(.05<=f['LaunchY']<=1)
                    left=e['px'][0]/32;right=left+e['width']/32
                    top=h-e['px'][1]/32;pivot_y=top-e['height']/32;mid=(left+right)/2
                    vaults.append(mid)
                    for endpoint in (left,right):
                        for dx in (-.4,0,.4):
                            self.assertTrue(solid(endpoint+dx,top-.01))
                            self.assertFalse(solid(endpoint+dx,top+.01))
                    dy=top+.8+f['LaunchY']-pivot_y
                    radius=math.hypot((right-left)/2,dy);angle=math.atan2((right-left)/2,dy)
                    for i in range(201):
                        a=-angle+2*angle*i/200
                        x=mid+radius*math.sin(a);y=pivot_y+radius*math.cos(a)
                        for dx in (-.4,0,.4):
                            for off in (-.8,0,.8):self.assertFalse(solid(x+dx,y+off),(name,x,y))
            self.assertEqual(len(vaults),count)
    def test_vault_recovery_ladders_clear_full_player_body(self):
        level=self.levels['CM02_POLE_VAULT_LAB']
        g=next(l for l in level['layerInstances'] if l['__identifier']=='Collisions')
        w,h,grid=g['__cWid'],g['__cHei'],g['__gridSize'];cells=g['intGridCsv']
        # Match the LDtk importer: 0.8 x 1.6 world units at 32 pixels/unit.
        half_w,half_h=12.8,25.6
        def clear(left,top,right,bottom):
            for row in range(h):
                for col in range(w):
                    if cells[row*w+col] and left<(col+1)*grid and right>col*grid and top<(row+1)*grid and bottom>row*grid:
                        return False
            return True
        found=set()
        for layer in level['layerInstances']:
            for e in layer['entityInstances']:
                f={v['__identifier']:v['__value'] for v in e['fieldInstances']}
                if f.get('Kind')!='Ladder':continue
                found.add(f['TriggerId'])
                x,top=e['px'];center=x+e['width']/2;end=top+e['height']
                wall={8810:320,8811:928}[f['TriggerId']]
                self.assertGreater(center-half_w,wall)
                self.assertLessEqual(x,wall+2*half_w) # reachable by walking against wall
                self.assertEqual(end,704) # recovery floor
                self.assertLess(top+half_h,608) # feet clear upper deck
                # Test the full aligned body from standing on the floor up to the ladder top.
                for k in range(129):
                    cy=(end-half_h)+(top-(end-half_h))*k/128
                    self.assertTrue(clear(center-half_w,cy-half_h,center+half_w,cy+half_h),(f['TriggerId'],cy))
                # A sideways dismount can move onto the deck without hitting its edge.
                for k in range(65):
                    cx=center+(wall-half_w-center)*k/64
                    self.assertTrue(clear(cx-half_w,top-half_h,cx+half_w,top+half_h))
        self.assertEqual(found,{8810,8811})
    def test_independent_ability_flags(self):
        s=json.loads((PHYSICS/'CM02Movement.json').read_text())
        for k in ('DashEnabled','GlideEnabled','CrouchEnabled','AirJumpEnabled','BounceEnabled','PogoEnabled','PoleVaultEnabled','GrapplePullEnabled','GrappleSwingEnabled'):
            self.assertIs(s[k],True)
    def test_configuration_ranges(self):
        s=json.loads((PHYSICS/'CM02Movement.json').read_text())
        self.assertTrue(0<s['CrouchHeightFraction']<1)
        self.assertTrue(0<s['GlideGravityMultiplier']<=1)
        self.assertGreater(s['DashCooldownTicks'],s['DashTicks'])
        self.assertGreater(s['SprintSpeedMultiplier'],1)
        self.assertGreater(s['SlideMaximumSpeed'],s['SlideEntrySpeed'])
        self.assertEqual(s['AirJumps'],1)
        self.assertEqual(s['WallClingTicks'],0) # Unlimited by default; optional positive duration.
    def test_dash_disk_supports_character_contacts(self):
        d=json.loads((PHYSICS/'DynamicBodies.json').read_text())
        bodies=next(v['CM02_DASH_LAB'] for v in d.values() if isinstance(v,dict) and 'CM02_DASH_LAB' in v)
        self.assertGreaterEqual(len(bodies),2)
        for b in bodies:
            self.assertIn('Character',b['CollisionMask'])
            if b.get('RotationEnabled'):self.assertTrue(b['ShapeCharacterCoupling'])
if __name__=='__main__':unittest.main()
