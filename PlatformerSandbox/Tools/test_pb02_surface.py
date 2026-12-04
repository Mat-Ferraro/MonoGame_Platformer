"""Independent authored-content preflight; not a substitute for C# execution."""
import json, math, unittest
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
LEVEL = 'SURFACE_INTERACTION_LAB'

def load(path):
    return json.loads((ROOT / path).read_text(encoding='utf-8-sig'))

def fields(entity):
    return {f['__identifier']: f['__value'] for f in entity['fieldInstances']}

def cross(a,b,c):
    return (b[0]-a[0])*(c[1]-a[1])-(b[1]-a[1])*(c[0]-a[0])

class SurfaceContentTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.project=load('Content/Levels/SurfaceInteractionLab.ldtk')
        cls.level=cls.project['levels'][0]
        cls.entities=[e for l in cls.level['layerInstances'] for e in l.get('entityInstances',[])]
        cls.surfaces={fields(e)['ColliderId']:e for e in cls.entities if e['__identifier']=='RigidSurface'}
        cls.fixtures=load('Content/Physics/DynamicBodies.json')['Levels']
    def test_station_types_and_motion(self):
        self.assertEqual(LEVEL,self.level['identifier'])
        self.assertEqual(set(range(8101,8119)),set(self.surfaces))
        self.assertEqual(18,len([e for e in self.entities if e['__identifier']=='RigidSurface']))
        actual=[fields(self.surfaces[i]) for i in range(8101,8108)]
        self.assertEqual(['Ramp','Circle','Capsule','Ramp','Capsule','Box','Circle'],[f['Shape'] for f in actual])
        self.assertTrue(all(f['VelocityX']==f['VelocityY']==f['AngularTravelDegrees']==0 for f in actual[:3]))
        self.assertEqual([0,2.5],[f['VelocityY'] for f in actual[3:5]])
        self.assertEqual([[0,0],[0,2],[1.5,2]],json.loads(actual[3]['WaypointOffsets']))
        self.assertTrue(all(json.loads(fields(e)['WaypointOffsets'])==[] for i,e in self.surfaces.items() if i!=8104))
        self.assertNotEqual(0,actual[5]['VelocityX']);self.assertNotEqual(0,actual[5]['AngularTravelDegrees'])
        self.assertEqual(0,actual[6]['AngularTravelDegrees'])
        self.assertEqual(60,actual[6]['ContinuousSpinDegreesPerSecond'])
        self.assertTrue(all(fields(e)['ContinuousSpinDegreesPerSecond']==0 for i,e in self.surfaces.items() if i!=8107))
    def test_steep_ramp_thresholds(self):
        for ident,minimum,maximum in [(8116,59,61),(8117,75,77)]:
            e=self.surfaces[ident];f=fields(e)
            self.assertEqual('Ramp',f['Shape'])
            self.assertEqual(896,e['px'][1]+e['height'])
            self.assertTrue(all(f[k]==0 for k in ['VelocityX','VelocityY','AngularTravelDegrees']))
            angle=math.degrees(math.atan2(e['height'],e['width']))
            self.assertTrue(minimum<angle<maximum)
            self.assertGreater(angle,45)
    def test_valley_segments_meet_at_exact_endpoints(self):
        previous=None
        for i in range(8108,8116):
            e=self.surfaces[i]; f=fields(e);v=json.loads(f['Vertices']);self.assertEqual('Polygon',f['Shape'])
            self.assertTrue(all(cross(v[k],v[(k+1)%4],v[j])>0 for k in range(4) for j in range(4) if j not in (k,(k+1)%4)))
            left=e['height']/64+v[3][1];right=e['height']/64+v[2][1]
            if previous is not None:self.assertAlmostEqual(previous,left)
            previous=right
    def test_surface_player_and_sleep_fixtures(self):
        self.assertTrue(all('Character' in b['CollisionMask'] and b['AllowSleep'] for b in self.fixtures[LEVEL]))
        self.assertTrue(all(b['ShapeCharacterCoupling'] for b in self.fixtures[LEVEL] if b.get('RotationEnabled')))
    def test_entity_definitions_and_unique_ids(self):
        defn=next(e for e in self.project['defs']['entities'] if e['identifier']=='RigidSurface')
        known={f['identifier'] for f in defn['fieldDefs']}
        for e in self.surfaces.values():
            self.assertEqual(known,set(fields(e)))
            self.assertGreater(e['width'],0);self.assertGreater(e['height'],0)
            self.assertEqual(defn['uid'],e['defUid'])
        self.assertEqual(len(self.entities),len({e['iid'] for e in self.entities}))
    def test_initial_clearance(self):
        # Conservative envelopes are sufficient to certify initial separation here.
        height=self.level['pxHei']; station_boxes=[]
        for e in self.surfaces.values():
            x,y=e['px'];station_boxes.append((x/32,(height-y-e['height'])/32,(x+e['width'])/32,(height-y)/32))
        grid=next(l for l in self.level['layerInstances'] if l['__identifier']=='Collisions');w=grid['__cWid'];g=grid['__gridSize']/32
        terrain=[(i%w*g,height/32-(i//w+1)*g,(i%w+1)*g,height/32-i//w*g) for i,v in enumerate(grid['intGridCsv']) if v]
        def intersects(a,b):return min(a[2],b[2])-max(a[0],b[0])>1e-8 and min(a[3],b[3])-max(a[1],b[1])>1e-8
        boxes=[]
        for body in self.fixtures[LEVEL]:
            x,y=body['X'],body['Y'];hx,hy=body['HalfWidth'],body['HalfHeight'];a=body.get('Angle',0)
            ex=abs(math.cos(a))*hx+abs(math.sin(a))*hy;ey=abs(math.sin(a))*hx+abs(math.cos(a))*hy
            box=(x-ex,y-ey,x+ex,y+ey)
            self.assertFalse(any(intersects(box,b) for b in terrain+station_boxes+boxes),body)
            boxes.append(box)
    def test_sleep_stack_is_flat_and_supported(self):
        stack=[b for b in self.fixtures[LEVEL] if 11<=b["Id"]<=13]
        self.assertEqual([11,12,13],[b['Id'] for b in stack])
        self.assertTrue(all(b['AllowSleep'] and not b.get('RotationEnabled',False) for b in stack))
        self.assertEqual(4,stack[0]['Y']-stack[0]['HalfHeight'])
        for a,b in zip(stack,stack[1:]):
            self.assertEqual(a['Y']+a['HalfHeight'],b['Y']-b['HalfHeight'])
            self.assertLessEqual(b['HalfWidth'],a['HalfWidth'])
            self.assertEqual(a['X'],b['X'])
    def test_mixed_push_chain_fixture(self):
        a,b=[b for b in self.fixtures[LEVEL] if b['Id'] in (14,15)]
        self.assertEqual(('Box','Circle'),(a['ShapeKind'],b['ShapeKind']))
        self.assertEqual(a['X']+a['HalfWidth'],b['X']-b['HalfWidth'])
        self.assertEqual(a['Y'],b['Y'])
        self.assertTrue(a['UseAngularContacts'] and b['ShapeCharacterCoupling'])
        self.assertTrue(all('Character' in x['CollisionMask'] and 'AngularDynamic' in x['CollisionMask'] for x in (a,b)))
    def test_compound_marker_and_mixed_sleep_stack(self):
        e=self.surfaces[8118];f=fields(e);rows=json.loads(f['Vertices'])
        self.assertEqual('CompoundBoxes',f['Shape']);self.assertEqual(3,len(rows))
        self.assertTrue(all(len(r)==5 and r[2]>0 and r[3]>0 and r[4]==0 for r in rows))
        self.assertEqual(e['width']/32,max(x+hx for x,y,hx,hy,a in rows)-min(x-hx for x,y,hx,hy,a in rows))
        self.assertEqual(e['height']/32,max(y+hy for x,y,hx,hy,a in rows)-min(y-hy for x,y,hx,hy,a in rows))
        self.assertFalse(any(abs(x)<hx and abs(y-.25)<hy for x,y,hx,hy,a in rows))
        self.assertTrue(all(f[k]==0 for k in ['VelocityX','VelocityY','AngularTravelDegrees','ContinuousSpinDegreesPerSecond']))
        a,b=[b for b in self.fixtures[LEVEL] if b['Id'] in (16,17)]
        self.assertEqual(a['Y']+a['HalfHeight'],b['Y']-b['HalfHeight'])
        self.assertEqual(a['X'],b['X']);self.assertTrue(b['RotationEnabled']);self.assertFalse(a.get('RotationEnabled',False))
    def test_polygon_vertices_and_extents(self):
        for level in [LEVEL,'ENGINE_INTEGRATION_LAB']:
            for b in self.fixtures[level]:
                if b.get('ShapeKind')!='Polygon':continue
                v=b['Vertices'];n=len(v)
                self.assertTrue(3<=n<=128)
                self.assertTrue(all(cross(v[i],v[(i+1)%n],v[j])>1e-12 for i in range(n) for j in range(n) if j not in (i,(i+1)%n)))
                terms=[v[i][0]*v[(i+1)%n][1]-v[(i+1)%n][0]*v[i][1] for i in range(n)]
                center=[sum((v[i][k]+v[(i+1)%n][k])*terms[i] for i in range(n))/(3*sum(terms)) for k in (0,1)]
                for k,name in enumerate(('HalfWidth','HalfHeight')):self.assertAlmostEqual(b[name],max(abs(p[k]-center[k]) for p in v))
                self.assertTrue(b['RotationEnabled']);self.assertGreater(b['Mass'],0)
    def test_integration_regression_fixtures_retained(self):
        self.assertEqual(list(range(1,18)),[b['Id'] for b in self.fixtures[LEVEL]])
        self.assertEqual(list(range(1,22)),[b['Id'] for b in self.fixtures['ENGINE_INTEGRATION_LAB']])
        self.assertEqual('Polygon',self.fixtures['ENGINE_INTEGRATION_LAB'][-1]['ShapeKind'])
        self.assertTrue(all('AngularDynamic' in b['CollisionMask'] for b in self.fixtures[LEVEL]))
    def test_death_effect_manifest(self):
        bindings=load('Content/Particles/P04_EventBindings.json')
        effects=load('Content/Particles/P04_GameplayEffects.json')
        effect=next(e for e in effects['effects'] if e['id']==bindings['playerDied'])
        emitters={e['id']:e for e in effects['emitters']}
        self.assertEqual('fx.death',effect['id'])
        self.assertTrue(all(part['space']=='World' and part['anchor']=='Fixed' for part in effect['parts']))
        self.assertTrue(all(0<emitters[part['emitterId']]['burstCount']<=part['capacity'] for part in effect['parts']))
    def test_menu_cleanup_retains_legacy_assets(self):
        nav=(ROOT/'PlatformerSandbox.Gameplay/GameFlow/GameUiNavigation.cs').read_text()
        visible=nav.split('private static readonly IReadOnlyList<GameUiMenuItem> _items',1)[1].split('public static IReadOnlyList<GameUiMenuItem> Items',1)[0]
        self.assertIn('GameLevelIds.SurfaceInteractionLab',visible)
        for retired in ('MaterialShowcaseTest','LightTypesLab'):
            self.assertNotIn('GameLevelIds.'+retired,visible)
            self.assertTrue((ROOT/'Content/Levels'/f'{retired}.ldtk').exists())

if __name__=='__main__':unittest.main()
