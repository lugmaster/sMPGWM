"""Appearance defaults, validation, and Blender rendering overrides."""

import re


APPEARANCE_PRESETS = {
    'realistic': {
        'use_antialiasing': True, 'alpha_clip': 127, 'median_filter_size': None,
    },
    'pixel-art-dusty-space': {
        'alpha_clip': 127, 'median_filter_size': None, 'use_palette': True, 'preserve_custom_colors': True,
        'trim_pixel_edges': 1, 'outline_colors': ['#000000', '#ffffff'],
    },
    'pixel-art-2bit-demichrome-32x': {
        'alpha_clip': 127, 'median_filter_size': None, 'use_palette': True, 'preserve_custom_colors': True,
        'trim_pixel_edges': 1, 'outline_colors': ['#323c5a'],
    },
    'pixel-art-steam-lords-32x': {
        'alpha_clip': 127, 'median_filter_size': None, 'use_palette': True, 'preserve_custom_colors': True,
        'trim_pixel_edges': 1, 'outline_colors': [],
    },
    'pixel-art-sweetie-16-32x': {
        'alpha_clip': 127, 'median_filter_size': None, 'use_palette': True, 'preserve_custom_colors': True,
        'trim_pixel_edges': 1, 'outline_colors': ['#000000'],
    },
}


def validate_appearance_settings(template, payload):
    if type(payload) is not dict:
        raise ValueError('appearance_settings must be a JSON object.')
    defaults = APPEARANCE_PRESETS[template]
    unknown = set(payload) - set(defaults)
    if unknown:
        raise ValueError('Unavailable appearance settings: ' + ', '.join(sorted(str(key) for key in unknown)))
    settings = {**defaults, **payload}
    for name in ('use_antialiasing', 'use_palette', 'preserve_custom_colors'):
        if name in settings and type(settings[name]) is not bool:
            raise ValueError(f'{name} must be boolean.')
    alpha_clip = settings['alpha_clip']
    if alpha_clip is not None and (type(alpha_clip) is not int or not 0 <= alpha_clip <= 254):
        raise ValueError('alpha_clip must be null or an integer from 0 to 254.')
    median = settings['median_filter_size']
    if median is not None and (type(median) is not int or median not in (3, 5, 7)):
        raise ValueError('median_filter_size must be null, 3, 5, or 7.')
    if 'trim_pixel_edges' in settings:
        trim = settings['trim_pixel_edges']
        if type(trim) is not int or not 0 <= trim <= 4:
            raise ValueError('trim_pixel_edges must be an integer from 0 to 4.')
        colors = settings['outline_colors']
        if type(colors) is not list or len(colors) > 4:
            raise ValueError('outline_colors must be an array of up to four hex colors.')
        for color in colors:
            if type(color) is not str or not re.fullmatch(r'#[0-9a-fA-F]{6}', color):
                raise ValueError('Each outline color must use #RRGGBB format.')
        settings['outline_colors'] = [color.lower() for color in colors]
    return settings


def appearance_overrides(template, settings):
    settings = validate_appearance_settings(template, settings)
    overrides = {
        'USE_ANTIALIASING': settings.get('use_antialiasing', False),
        'ALPHA_CLIP': settings['alpha_clip'],
        'MEDIAN_FILTER_SIZE': settings['median_filter_size'],
        'PALETTE_NAME': None,
        'TRIM_PIXEL_EDGES': None,
        'PIXEL_OUTLINE_COLORS': [],
        'PRESERVE_CUSTOM_COLORS': False,
    }
    if 'use_palette' in settings:
        if settings['use_palette']:
            overrides['PALETTE_NAME'] = template.removeprefix('pixel-art-')
            overrides['PRESERVE_CUSTOM_COLORS'] = settings['preserve_custom_colors']
        overrides['TRIM_PIXEL_EDGES'] = settings['trim_pixel_edges'] or None
        for color in settings['outline_colors']:
            overrides['PIXEL_OUTLINE_COLORS'].append(tuple(int(color[index:index + 2], 16) for index in (1, 3, 5)) + (255,))
    return overrides
