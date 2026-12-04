"""GP01 Pass 01 authored content and integration preflight (not a C# test)."""
import json
import math
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
LEVELS = ROOT / 'Content' / 'Levels'
CATALOG = json.loads((ROOT / 'Content/Physics/GP01Combat.json').read_text())

class GP01ContentTests(unittest.TestCase):
    def test_six_unique_registered_levels(self):
        files = list(LEVELS.glob('GP01_*.ldtk'))
        self.assertEqual(6, len(files))
        ids = [json.loads(p.read_text())['levels'][0]['identifier'] for p in files]
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(set(ids), set(CATALOG))
        registry = (ROOT / 'PlatformerSandbox.Gameplay/GameFlow/GameSceneCoordinator.cs').read_text()
        for id in ids:
            self.assertIn('"'+id+'"', registry)

    def test_collision_spawn_and_target_geometry(self):
        for file in LEVELS.glob('GP01_*.ldtk'):
            with self.subTest(file=file.name):
                project = json.loads(file.read_text()); level = project['levels'][0]
                self.assertFalse(project['externalLevels'])
                layers = {l['__identifier']:l for l in level['layerInstances']}
                grid = layers['Collisions']; w,h = grid['__cWid'],grid['__cHei']; g=grid['__gridSize']
                self.assertEqual(g,32); cells=grid['intGridCsv']; self.assertEqual(w*h,len(cells))
                self.assertTrue(all(v in (0,1) for v in cells))
                self.assertEqual(w*g, level['pxWid']); self.assertEqual(h*g,level['pxHei'])
                spawn=[e for e in layers['Entities']['entityInstances'] if e['__identifier']=='PlayerSpawn']; self.assertEqual(1,len(spawn))
                self.assertEqual([0,0],spawn[0]['__pivot'])
                def clear(x,y,width,height):
                    for gx in range(math.floor(x-width/2+1e-8),math.ceil(x+width/2-1e-8)):
                        for gy in range(math.floor(y-height/2+1e-8),math.ceil(y+height/2-1e-8)):
                            self.assertTrue(0<=gx<w and 0<=gy<h)
                            self.assertEqual(0,cells[(h-1-gy)*w+gx],(file.name,x,y,gx,gy))
                ent=spawn[0];clear((ent['px'][0]+ent['width']/2)/g,(level['pxHei']-ent['px'][1]-ent['height'])/g+.8,.8,1.6)
                ids={1}
                for target in CATALOG[level['identifier']]['Targets']:
                    self.assertNotIn(target['Id'],ids);ids.add(target['Id']);clear(target['X'],target['Y'],target['Width'],target['Height'])

    def test_asymmetric_defaults_and_authored_profiles(self):
        core=(ROOT/'PlatformerSandbox.Gameplay/Combat/CombatWorld.cs').read_text()
        definitions=(ROOT/'PlatformerSandbox.Gameplay/Combat/CombatLabCatalog.cs').read_text()
        self.assertIn('HurtScale { get; init; } = 1.1',core)
        self.assertIn('HitScale { get; init; }=1.1',core)
        self.assertIn('HurtScale=.9',definitions)
        self.assertIn('StartupTicks=27',definitions)
        self.assertIn('HitScale=.9',definitions)
        self.assertTrue(any(t['Scripted'] for v in CATALOG.values() for t in v['Targets']))
        basic=CATALOG['GP01_COMBAT_BASICS_LAB']['Targets']
        self.assertTrue(any(t['Profile']['DamageMultipliers'].get('Physical')==0 for t in basic))
        self.assertTrue(any(t['Profile']['DamageMultipliers'].get('Physical')==.5 for t in basic))

    def test_audio_reuses_existing_assets(self):
        cues=json.loads((ROOT/'Content/Audio/cues.json').read_text())['cues']
        ids=[c['id'] for c in cues];self.assertEqual(len(ids),len(set(ids)))
        existing={s for c in cues if not c['id'].startswith('combat.') for s in c['samples']}
        combat=[c for c in cues if c['id'].startswith('combat.')];self.assertEqual(4,len(combat))
        for c in combat:self.assertTrue(set(c['samples'])<=existing)

    def test_world_and_host_wiring(self):
        world=(ROOT/'PlatformerSandbox.Gameplay/World/WorldSession.cs').read_text()
        host=(ROOT/'Source/Game1.cs').read_text()
        self.assertIn('CombatEvents=WorldCombatAdapter.Advance',world)
        self.assertIn('return CompleteCombat(result)',world)
        self.assertIn('PrepareGpCombat(preparedLdtkWorld',host)
        self.assertIn('PresentGpCombat(clockWorld,committed)',host)
        self.assertIn('DrawGpCombatWorld(camera,clockWorld.Combat)',host)
        self.assertIn('CombatLevelSelect',host)

if __name__=='__main__':unittest.main()
