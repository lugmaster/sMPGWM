"""HTTP regressions for independent named recipe libraries."""

from copy import deepcopy
import hashlib
import json
import unittest
from unittest.mock import patch

import test_web
from recipe_renderer import resolve_recipe
from recipe_service import DEFAULT_COLLECTION_ID, DEFAULT_UNIVERSE_ID
from universe_settings import GENERATOR_VERSION


class RecipeWebTests(unittest.TestCase):
    setUp = test_web.UniverseWebTests.setUp
    tearDown = test_web.UniverseWebTests.tearDown
    request = test_web.UniverseWebTests.request

    def publish_members(self, content):
        members = {'orb_presets': [], 'colors': {}}
        for orb in content['orb_presets']:
            status, saved = self.request('/api/recipes/orb/save', {
                'name': orb['name'], 'content': {'orb_presets': [orb], 'colors': content['colors']}})
            self.assertEqual(status, 200, saved)
            status, members = self.request('/api/recipes/collection/member', {
                'content': members, 'orb_id': saved['id'], 'revision': saved['revision']})
            self.assertEqual(status, 200, members)
        return members

    def test_individual_publication_rejects_invalid_drafts_atomically(self):
        _, default = self.request('/api/recipes/collection/load', {'id': DEFAULT_COLLECTION_ID})
        content = deepcopy(default['content'])
        content['orb_presets'] = content['orb_presets'][:1]
        content['orb_presets'][0]['tuples'] = content['orb_presets'][0]['tuples'][:1]
        payload = {'name': 'Reusable', 'content': content}
        status, saved = self.request('/api/recipes/orb/save', payload)
        self.assertEqual(status, 200, saved)
        self.assertEqual(saved['id'], content['orb_presets'][0]['orb_preset_id'])
        directory = self.root / 'orb_presets'
        before = {path.relative_to(directory): path.read_bytes() for path in directory.rglob('*') if path.is_file()}
        for defect in ('empty', 'roles', 'sizes', 'layers', 'colors', 'duplicates'):
            invalid = deepcopy(payload)
            orb = invalid['content']['orb_presets'][0]
            if defect == 'empty':
                orb['tuples'] = []
            elif defect == 'roles':
                orb['body_roles'] = []
            elif defect == 'sizes':
                orb['size_types'] = ['unknown']
            elif defect == 'layers':
                orb['construction']['layers'] = {}
            elif defect == 'colors':
                invalid['content']['colors'] = {}
            else:
                orb['tuples'] *= 2
            with self.subTest(defect=defect):
                self.assertEqual(self.request('/api/recipes/orb/save', invalid)[0], 400)
                self.assertEqual(before, {path.relative_to(directory): path.read_bytes()
                                         for path in directory.rglob('*') if path.is_file()})
        self.assertEqual(self.request('/api/recipes/orb/load', {'id': saved['id'], 'revision': saved['revision']})[1], saved)
        status, copied = self.request('/api/recipes/orb/save', {**payload, 'name': 'Separate', 'save_as': True})
        self.assertEqual(status, 200, copied)
        self.assertNotEqual(saved['id'], copied['id'])
        self.assertEqual(self.request('/api/recipes/collection/load', {'id': DEFAULT_COLLECTION_ID})[1], default)

    def test_member_api_pins_exact_revisions_and_requires_explicit_replace(self):
        _, default = self.request('/api/recipes/collection/load', {'id': DEFAULT_COLLECTION_ID})
        member = default['content']['orb_presets'][0]
        status, extracted = self.request('/api/recipes/orb/extract', {
            'collection_id': default['id'], 'collection_revision': default['revision'],
            'orb_id': member['orb_preset_id']})
        self.assertEqual(status, 200, extracted)
        payload = {'content': {'orb_presets': [], 'colors': {}},
                   'orb_id': extracted['id'], 'revision': extracted['revision']}
        status, content = self.request('/api/recipes/collection/member', payload)
        self.assertEqual(status, 200, content)
        self.assertEqual(content['member_pins'][0]['revision'], extracted['revision'])
        payload['content'] = content
        self.assertEqual(self.request('/api/recipes/collection/member', payload)[0], 400)
        changed = deepcopy(extracted['content'])
        changed['orb_presets'][0]['tuples'] = changed['orb_presets'][0]['tuples'][:1]
        _, newer = self.request('/api/recipes/orb/save', {
            'id': extracted['id'], 'name': 'Newer', 'content': changed})
        status, saved = self.request('/api/recipes/collection/save', {'name': 'Pinned', 'content': content})
        self.assertEqual(status, 200, saved)
        self.assertEqual(saved['content']['member_pins'][0]['revision'], extracted['revision'])
        payload.update(revision=newer['revision'], replace=True)
        status, replaced = self.request('/api/recipes/collection/member', payload)
        self.assertEqual(status, 200, replaced)
        self.assertEqual(replaced['member_pins'][0]['revision'], newer['revision'])
        self.assertEqual(self.request('/api/recipes/collection/load', {'id': saved['id']})[1], saved)

    def test_collection_api_cannot_publish_an_unsaved_valid_orb(self):
        _, default = self.request('/api/recipes/collection/load', {'id': DEFAULT_COLLECTION_ID})
        content = deepcopy(default['content'])
        content['orb_presets'][0]['orb_preset_id'] = 'a' * 32
        self.assertEqual(self.request('/api/recipes/collection/save', {'name': 'Unsaved', 'content': content})[0], 400)
        forged = self.server.recipes.pin_collection(content)
        self.assertEqual(self.request('/api/recipes/collection/save', {'name': 'Forged pin', 'content': forged})[0], 400)
        for malformed in ([], None, {'model_version': 3, 'member_pins': []}):
            self.assertEqual(self.request('/api/recipes/collection/save', {'name': 'Malformed', 'content': malformed})[0], 400)

    def completed_preview(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        _, saved = self.request('/api/recipes/collection/load', {'id': bootstrap['collections'][0]['id']})
        orb = deepcopy(saved['content']['orb_presets'][0])
        color = deepcopy(saved['content']['colors'][orb['tuples'][0]['color_preset_id']])
        job_id = 'f' * 32
        self.server.recipe_jobs[job_id] = {
            'id': job_id, 'status': 'complete', 'preview_world_seed': 1,
            'recipe': resolve_recipe(orb, color, 1), 'provenance': deepcopy(orb['provenance'])}
        return {'job_id': job_id, 'orb': orb, 'color': color, 'seed': 1, 'frames': [0]}

    def test_duplicate_tuple_does_not_increase_count(self):
        payload = self.completed_preview()
        original = deepcopy(payload['orb'])
        status, result = self.request('/api/recipes/tuples/add', payload)
        self.assertEqual(status, 200)
        self.assertEqual(result['added'], 0)
        self.assertEqual(result['duplicates'], 1)
        self.assertEqual(result['orb'], original)
        payload['frames'] = [1, 1, 8]
        status, result = self.request('/api/recipes/tuples/add', payload)
        self.assertEqual(status, 200)
        self.assertEqual(result['added'], 2)
        self.assertEqual(result['duplicates'], 1)
        self.assertEqual(len(result['orb']['tuples']), len(original['tuples']) + 2)

    def test_stale_preview_construction_and_seed_rejected(self):
        original = self.completed_preview()
        for field in ('dither', 'rotation_radians', 'light_origin', 'seed_salt', 'seed', 'provenance'):
            payload = deepcopy(original)
            if field == 'dither':
                payload['orb']['construction'][field] = not payload['orb']['construction'][field]
            elif field == 'rotation_radians':
                payload['orb']['construction'][field] += 0.2
            elif field == 'light_origin':
                payload['orb']['construction'][field] = [0.0, 0.0]
            elif field == 'seed_salt':
                payload['orb'][field] += '-changed'
            elif field == 'provenance':
                payload['orb'][field]['adapter_fingerprint'] = 'f' * 64
            else:
                payload[field] += 1
            with self.subTest(field=field):
                status, result = self.request('/api/recipes/tuples/add', payload)
                self.assertEqual(status, 400)
                self.assertIn('changed', result['error'])

    def test_unfinished_preview_and_invalid_frames_rejected(self):
        payload = self.completed_preview()
        for frames in ([9], [-1], [True], [], '0'):
            payload['frames'] = frames
            self.assertEqual(self.request('/api/recipes/tuples/add', payload)[0], 400)
        payload['frames'] = [0]
        self.server.recipe_jobs[payload['job_id']]['status'] = 'running'
        self.assertEqual(self.request('/api/recipes/tuples/add', payload)[0], 400)

    def test_defaults_and_independent_save(self):
        status, bootstrap = self.request('/api/recipes/bootstrap')
        self.assertEqual(status, 200)
        collection = bootstrap['collections'][0]
        universe = bootstrap['universes'][0]
        status, loaded = self.request('/api/recipes/collection/load', {'id': collection['id']})
        self.assertEqual(status, 200)
        self.assertTrue(loaded['readiness']['ready'])
        _, settings = self.request('/api/recipes/universe/load', {'id': universe['id']})
        changed = deepcopy(settings['content'])
        changed['placement'] = 'isolated'
        status, saved = self.request('/api/recipes/universe/save', {
            'id': settings['id'], 'name': 'Independent geometry', 'content': changed, 'save_as': True})
        self.assertEqual(status, 200)
        self.assertNotEqual(settings['id'], saved['id'])
        self.assertNotEqual(settings['revision'], saved['revision'])
        _, again = self.request('/api/recipes/collection/load', {'id': loaded['id']})
        self.assertEqual(loaded['revision'], again['revision'])
        status, original = self.request('/api/recipes/universe/load', {
            'id': settings['id'], 'revision': settings['revision']})
        self.assertEqual(status, 200)
        self.assertEqual(original['content'], settings['content'])

    def test_generation_settings_reject_unknown_choices_versions_and_internal_controls(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        settings = bootstrap['settings']
        self.assertEqual(settings['generator_version'], GENERATOR_VERSION)
        self.assertEqual(set(settings), {'generator_version', 'universe_size', 'planets', 'moons', 'small_systems', 'placement'})
        for field, value in (('universe_size', 'extra_large'), ('planets', 'lots'), ('moons', 2),
                             ('small_systems', None), ('placement', 'random'),
                             ('generator_version', 'future-version'), ('generator_version', 'universe-v1'),
                             ('generator_version', 'universe-v2'), ('layout_count', 3),
                             ('seed', 42), ('width_world', 192000)):
            with self.subTest(field=field):
                status, _ = self.request('/api/recipes/universe/save', {
                    'name': 'Invalid settings', 'content': {**settings, field: value}})
                self.assertEqual(status, 400)

    def test_batch_admission_pins_inputs_and_checks_count_and_overflow(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        payload = {'collection_id': DEFAULT_COLLECTION_ID, 'universe_id': DEFAULT_UNIVERSE_ID,
                   'seed': 100, 'output_count': 3}
        with patch('recipe_generate.generate_recipe_batch', return_value={'outputs': []}) as generate:
            for seed, count in ((0, 0), (0, 21), (0, True), (0, 1.5), (2**53 - 1, 2)):
                with self.subTest(seed=seed, count=count):
                    self.assertEqual(self.request('/api/recipes/generate', {
                        **payload, 'seed': seed, 'output_count': count})[0], 400)
            generate.assert_not_called()
            status, admitted = self.request('/api/recipes/generate', payload)
            self.assertEqual(status, 200, admitted)
            self.server.worker.join(timeout=10)
            self.assertFalse(self.server.worker.is_alive())
            generate.assert_called_once()
            kwargs = generate.call_args.kwargs
            self.assertEqual(kwargs['output_count'], 3)
            self.assertEqual(kwargs['seed'], 100)
            self.assertEqual(kwargs['collection_revision'], bootstrap['collections'][0]['current_revision'])
            self.assertEqual(kwargs['universe_revision'], bootstrap['universes'][0]['current_revision'])

    def test_default_writes_and_reserved_names_are_rejected_without_mutation(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        before = {path.relative_to(self.root).as_posix(): path.read_bytes()
                  for directory in ('orb_collections', 'universe_presets')
                  for path in (self.root / directory).rglob('*') if path.is_file()}
        for kind, identity, listing in (('collection', DEFAULT_COLLECTION_ID, bootstrap['collections']),
                                        ('universe', DEFAULT_UNIVERSE_ID, bootstrap['universes'])):
            self.assertTrue(next(item for item in listing if item['id'] == identity)['read_only'])
            _, loaded = self.request('/api/recipes/' + kind + '/load', {'id': identity})
            self.assertTrue(loaded['read_only'])
            content = deepcopy(loaded['content'])
            if kind == 'collection':
                content['orb_presets'][0]['name'] = 'Overridden'
            else:
                content['placement'] = 'isolated'
            for payload in (
                {'id': identity, 'name': 'Default', 'content': content},
                {'id': identity, 'name': 'Renamed', 'content': content},
                {'name': ' default ', 'content': content},
                {'id': identity, 'save_as': True, 'name': 'DEFAULT', 'content': content},
            ):
                status, error = self.request('/api/recipes/' + kind + '/save', payload)
                self.assertEqual(status, 400, error)
            _, current = self.request('/api/recipes/' + kind + '/load', {'id': identity})
            self.assertEqual(current, loaded)
        after = {path.relative_to(self.root).as_posix(): path.read_bytes()
                 for directory in ('orb_collections', 'universe_presets')
                 for path in (self.root / directory).rglob('*') if path.is_file()}
        self.assertEqual(after, before)

    def test_default_save_as_creates_editable_copy_for_each_library(self):
        for kind, identity in (('collection', DEFAULT_COLLECTION_ID), ('universe', DEFAULT_UNIVERSE_ID)):
            _, original = self.request('/api/recipes/' + kind + '/load', {'id': identity})
            status, saved = self.request('/api/recipes/' + kind + '/save', {
                'id': identity, 'name': 'My copy', 'content': original['content'], 'save_as': True})
            self.assertEqual(status, 200)
            self.assertNotEqual(saved['id'], identity)
            self.assertFalse(saved['read_only'])
            content = deepcopy(saved['content'])
            if kind == 'collection':
                member = content['orb_presets'][0]
                status, orb = self.request('/api/recipes/orb/save', {
                    'name': 'My sun', 'content': {'orb_presets': [member], 'colors': content['colors']}})
                self.assertEqual(status, 200, orb)
                status, content = self.request('/api/recipes/collection/member', {
                    'content': content, 'orb_id': orb['id'], 'revision': orb['revision'], 'replace': True})
                self.assertEqual(status, 200, content)
            else:
                content['placement'] = 'isolated'
            status, edited = self.request('/api/recipes/' + kind + '/save', {
                'id': saved['id'], 'name': 'My edited copy', 'content': content})
            self.assertEqual(status, 200)
            self.assertNotEqual(edited['revision'], saved['revision'])
            _, current = self.request('/api/recipes/' + kind + '/load', {'id': identity})
            self.assertEqual(current, original)

    def test_incomplete_collection_saved_but_cannot_generate(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        status, saved = self.request('/api/recipes/collection/save', {
            'name': 'Incomplete', 'content': {'orb_presets': [], 'colors': {}}})
        self.assertEqual(status, 200)
        self.assertFalse(saved['readiness']['ready'])
        self.assertEqual(len(saved['readiness']['missing']), 12)
        universe = bootstrap['universes'][0]
        status, _ = self.request('/api/recipes/generate', {
            'collection_id': saved['id'], 'collection_revision': saved['revision'],
            'universe_id': universe['id'], 'universe_revision': universe['current_revision'], 'seed': 1})
        self.assertEqual(status, 400)

    def test_role_combinations_are_scene_independent_and_require_nonempty_sets(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        for scene in bootstrap['types']:
            self.assertEqual(set(scene['roles']), {'suns', 'planets', 'moons'})
        _, original = self.request('/api/recipes/collection/load', {'id': DEFAULT_COLLECTION_ID})
        content = deepcopy(original['content'])
        orb = next(orb for orb in content['orb_presets'] if orb['scene_type'] == 'terran_dry')
        orb['body_roles'] = ['suns']
        content['orb_presets'] = [orb]
        content = self.publish_members(content)
        status, saved = self.request('/api/recipes/collection/save', {'name': 'Sun only', 'content': content})
        self.assertEqual(status, 200, saved)
        self.assertEqual(saved['content']['orb_presets'][0]['body_roles'], ['suns'])
        self.assertEqual(len(saved['content']['orb_presets'][0]['size_types']), 4)
        self.assertTrue(all(saved['readiness']['coverage']['suns'].values()))
        self.assertEqual(len(saved['readiness']['missing']), 8)
        content = deepcopy(saved['content'])
        orb = deepcopy(content['orb_presets'][0])
        orb['body_roles'] = ['suns', 'planets', 'moons']
        status, individual = self.request('/api/recipes/orb/save', {
            'name': 'All-role orb', 'content': {'orb_presets': [orb], 'colors': content['colors']}})
        self.assertEqual(status, 200, individual)
        status, content = self.request('/api/recipes/collection/member', {
            'content': content, 'orb_id': individual['id'], 'revision': individual['revision'], 'replace': True})
        self.assertEqual(status, 200, content)
        status, saved = self.request('/api/recipes/collection/save', {
            'id': saved['id'], 'name': 'All roles', 'content': content})
        self.assertEqual(status, 200, saved)
        self.assertTrue(saved['readiness']['ready'])
        before = {path.relative_to(self.root).as_posix(): path.read_bytes()
                  for path in (self.root / 'orb_collections' / saved['id']).rglob('*') if path.is_file()}
        for field in ('body_roles', 'size_types'):
            invalid = deepcopy(saved['content'])
            invalid['orb_presets'][0][field] = []
            status, error = self.request('/api/recipes/collection/save', {
                'id': saved['id'], 'name': 'Invalid empty set', 'content': invalid})
            self.assertEqual(status, 400, error)
            self.assertIn('eligibility', error['error'])
        after = {path.relative_to(self.root).as_posix(): path.read_bytes()
                 for path in (self.root / 'orb_collections' / saved['id']).rglob('*') if path.is_file()}
        self.assertEqual(after, before)

    def test_short_export_paths_still_require_owned_checksums(self):
        folder = self.root / 'exports' / ('a' * 16)
        folder.mkdir(parents=True)
        data = b'PNG test data'
        (folder / 'overview.png').write_bytes(data)
        (folder / 'secret.json').write_text('{}')
        (folder / 'manifest.json').write_text(json.dumps({
            'status': 'complete', 'outputs': {'overview.png': hashlib.sha256(data).hexdigest()}}))
        self.assertEqual(self.request('/exports/' + 'a' * 16 + '/overview.png'), (200, data))
        self.assertEqual(self.request('/exports/' + 'a' * 16 + '/secret.json')[0], 404)
        self.assertEqual(self.request('/recipe-assets/unknown/frame_01/source.png')[0], 404)

    def test_collection_preview_serving_is_manifest_owned_and_verified(self):
        _, bootstrap = self.request('/api/recipes/bootstrap')
        _, loaded = self.request('/api/recipes/collection/load', {'id': bootstrap['collections'][0]['id']})
        self.assertEqual(len(loaded['previews']), 6)
        preview = loaded['previews'][0]
        status, data = self.request(preview['thumbnail_url'])
        self.assertEqual(status, 200)
        self.assertTrue(data.startswith(b'\x89PNG'))
        base = '/recipe-collection-assets/' + loaded['id'] + '/'
        self.assertEqual(self.request(base + 'preset.json')[0], 404)
        self.assertEqual(self.request(base + 'previews/manifest.json')[0], 404)
        self.assertEqual(self.request(base + '../config.json')[0], 404)
        path = self.server.recipes.collections.path(loaded['id'], 'previews/' + preview['file'])
        path.write_bytes(b'altered')
        self.assertEqual(self.request(preview['thumbnail_url'])[0], 400)

    def test_custom_preview_survives_save_reload_and_save_as(self):
        payload = self.completed_preview()
        orb, color = payload['orb'], payload['color']
        orb['orb_preset_id'] = 'c' * 32
        orb['name'] = 'Custom orb'
        orb['tuples'] = [{'frame_index': 0, 'color_preset_id': color['color_preset_id']}]
        content = {'orb_presets': [orb], 'colors': {color['color_preset_id']: color}}
        _, bootstrap = self.request('/api/recipes/bootstrap')
        _, default = self.request('/api/recipes/collection/load', {'id': bootstrap['collections'][0]['id']})
        _, image = self.request(default['previews'][0]['thumbnail_url'])
        job = self.server.recipe_jobs[payload['job_id']]
        folder = self.root / 'workspace/orb_drafts' / job['id'] / 'frame_01'
        folder.mkdir(parents=True)
        (folder / 'thumbnail.png').write_bytes(image)
        job.update(orb_preset_id=orb['orb_preset_id'], color_preset_id=color['color_preset_id'],
                   recipe=resolve_recipe(orb, color, 1), rendering_method='gl_compatibility', rendering_driver='opengl3',
                   files={'frame_01/thumbnail.png': hashlib.sha256(image).hexdigest(), 'frame_01/source.png': 'a' * 64})
        content = self.publish_members(content)
        status, saved = self.request('/api/recipes/collection/save', {'name': 'Custom', 'content': content})
        self.assertEqual(status, 200)
        self.assertEqual(len(saved['previews']), 1)
        self.assertEqual(saved['previews'][0]['orb_preset_id'], orb['orb_preset_id'])
        _, loaded = self.request('/api/recipes/collection/load', {'id': saved['id'], 'revision': saved['revision']})
        self.assertEqual(loaded['previews'], saved['previews'])
        status, copied = self.request('/api/recipes/collection/save', {
            'id': saved['id'], 'save_as': True, 'name': 'Custom copy', 'content': saved['content']})
        self.assertEqual(status, 200)
        self.assertEqual(len(copied['previews']), 1)
        self.assertEqual(self.request(copied['previews'][0]['thumbnail_url']), (200, image))
        job.update(preview_world_seed=2, recipe=resolve_recipe(orb, color, 2))
        status, resaved = self.request('/api/recipes/collection/save', {
            'id': saved['id'], 'name': saved['name'], 'content': saved['content']})
        self.assertEqual(status, 200)
        self.assertEqual({sample['preview_world_seed'] for sample in resaved['previews']}, {1, 2})
