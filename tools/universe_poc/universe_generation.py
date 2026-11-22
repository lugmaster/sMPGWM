"""Portable universe data determined solely by a collection, settings and seed."""

from copy import deepcopy
from fractions import Fraction

from orb_model import select_system
from preset_store import digest, encode
from universe_layout import angle_degrees, generate_universe_layout
from universe_settings import validate_settings


def build_universe(collection, settings, seed):
    validate_settings(settings)
    if type(seed) is not int or not 0 <= seed < 2**53:
        raise ValueError('World seed must be an integer in 0..9007199254740991')
    layout = generate_universe_layout(settings, seed)
    pins = {pin['orb_preset_id']: pin['revision'] for pin in collection.get('member_pins', [])}
    tuple_usage = {}
    for system in sorted(layout['systems'], key=lambda item: item['id']):
        for body, orb, item, surface_seed in select_system(collection['orb_presets'], system, seed, 0, tuple_usage):
            body.update(
                orb_preset_id=orb['orb_preset_id'],
                orb_preset_revision=orb.get('revision', digest(encode(orb))),
                orb_library_revision=pins.get(orb['orb_preset_id']),
                orb_preset_name=orb['name'], color_preset_id=item['color_preset_id'],
                tuple_id=digest(encode([item['frame_index'], item['color_preset_id']])),
                frame_index=item['frame_index'], frame_number=item['frame_index'] + 1,
                phase=item['frame_index'] / 9, resolved_surface_seed=surface_seed,
                type=orb['scene_type'], sprite_name=orb['name'])
            if body['kind'] != 'sun':
                light = orb['construction']['light_origin']
                captured_angle = angle_degrees(Fraction(str(light[0])) - Fraction(1, 2),
                                               Fraction(str(light[1])) - Fraction(1, 2))
                body['rotation_degrees'] = round((body['rotation_degrees'] - captured_angle) % 360, 3)
    return {'format_version': 1, 'seed': seed, 'collection': deepcopy(collection),
            'generation_settings': deepcopy(settings), 'layout': layout}
