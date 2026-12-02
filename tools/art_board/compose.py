"""Arrange exported game samples into a single, labeled PNG reference board."""

import json
import math
from pathlib import Path

from PIL import Image, ImageColor, ImageDraw, ImageFont


BACKGROUND = "#10141d"
CARD = "#1b2230"
TEXT = "#e9edf5"
MUTED = "#9eacc0"
ACCENT = "#90c7f5"
MARGIN = 40
GAP = 16
CARD_WIDTH = 272
PREVIEW = 224


def _font(size, bold=False):
    names = (
        "C:/Windows/Fonts/segoeuib.ttf" if bold else "C:/Windows/Fonts/segoeui.ttf",
        "DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf",
    )
    for name in names:
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default(size=size)


def _wrap(text, font, width):
    """Wrap by rendered width, splitting even a long asset ID without omission."""
    lines = []
    for paragraph in str(text).splitlines():
        remaining = paragraph.strip()
        while remaining:
            end = len(remaining)
            while end > 1 and font.getlength(remaining[:end]) > width:
                end -= 1
            if end < len(remaining):
                space = remaining.rfind(" ", 0, end + 1)
                if space > 0:
                    end = space
            lines.append(remaining[:end])
            remaining = remaining[end:].lstrip()
    return lines


def _lines(draw, x, y, lines, font, color, line_height):
    for line in lines:
        draw.text((x, y), line, font=font, fill=color)
        y += line_height
    return y


def compose(manifest_path: Path, output: Path, columns=8):
    """Read the exporter manifest and return the written PNG's (width, height)."""
    if not isinstance(columns, int) or columns < 1:
        raise ValueError("columns must be a positive integer")
    manifest_path = Path(manifest_path).resolve()
    samples = json.loads(manifest_path.read_text(encoding="utf-8-sig"))
    if not isinstance(samples, list) or not samples:
        raise ValueError("The game export manifest contains no samples")
    fonts = {"title": _font(36, True), "section": _font(26, True),
             "name": _font(18, True), "detail": _font(14), "source": _font(11)}
    sections = {}
    for sample in samples:
        image_path = (manifest_path.parent / sample["File"]).resolve()
        if not image_path.is_relative_to(manifest_path.parent):
            raise ValueError("Sample image must be inside the manifest directory")
        if not image_path.is_file():
            raise FileNotFoundError(image_path)
        entry = dict(sample)
        entry["path"] = image_path
        entry["name_lines"] = _wrap(sample["Name"], fonts["name"], CARD_WIDTH - 32)
        entry["detail_lines"] = _wrap(sample["Detail"], fonts["detail"], CARD_WIDTH - 32)
        entry["source_lines"] = _wrap(sample["Source"], fonts["source"], CARD_WIDTH - 32)
        colors = sample.get("Colors") or []
        entry["palette_rows"] = math.ceil(len(colors) / 12)
        entry["height"] = (PREVIEW + 40 + len(entry["name_lines"]) * 24
                           + len(entry["detail_lines"]) * 19 + 12
                           + len(entry["source_lines"]) * 15 + entry["palette_rows"] * 24 + 16)
        sections.setdefault(sample["Section"], []).append(entry)

    width = MARGIN * 2 + CARD_WIDTH * columns + GAP * (columns - 1)
    header_title = _wrap("sMPGWM / CURRENT ART REFERENCE", fonts["title"], width - MARGIN * 2)
    note_top = 50 + len(header_title) * 46
    header_note = _wrap("Gameplay previews. Samples normalized to fit; not world scale. "
                        "Names and palettes come from the current game assets.", fonts["detail"], width - MARGIN * 2)
    y = note_top + len(header_note) * 20 + 24
    layouts = []
    for section, entries in sections.items():
        title_lines = _wrap(section, fonts["section"], width - MARGIN * 2 - 90)
        layouts.append(("section", MARGIN, y, (title_lines, len(entries))))
        y += len(title_lines) * 34 + 16
        for row_start in range(0, len(entries), columns):
            row = entries[row_start:row_start + columns]
            row_height = max(entry["height"] for entry in row)
            for column, entry in enumerate(row):
                layouts.append(("card", MARGIN + column * (CARD_WIDTH + GAP), y, (entry, row_height)))
            y += row_height + GAP
        y += 30
    footer = _wrap(f"{len(samples)} labeled samples | {len(sections)} sections | "
                   "Full source references and image files: " + manifest_path.name,
                   fonts["detail"], width - MARGIN * 2)
    height = y + len(footer) * 20 + MARGIN
    board = Image.new("RGB", (width, height), BACKGROUND)
    draw = ImageDraw.Draw(board)
    draw.rectangle((MARGIN, 30, MARGIN + 48, 34), fill=ACCENT)
    _lines(draw, MARGIN, 45, header_title, fonts["title"], TEXT, 46)
    _lines(draw, MARGIN, note_top, header_note, fonts["detail"], MUTED, 20)

    for kind, x, top, data in layouts:
        if kind == "section":
            title_lines, count = data
            _lines(draw, x, top, title_lines, fonts["section"], TEXT, 34)
            draw.text((width - MARGIN, top + 7), f"{count} samples", font=fonts["detail"],
                      fill=ACCENT, anchor="ra")
            continue
        entry, row_height = data
        draw.rounded_rectangle((x, top, x + CARD_WIDTH, top + row_height), radius=10, fill=CARD)
        left = x + (CARD_WIDTH - PREVIEW) // 2
        preview_top = top + 16
        for tile_y in range(0, PREVIEW, 16):
            for tile_x in range(0, PREVIEW, 16):
                shade = "#171c27" if (tile_x // 16 + tile_y // 16) % 2 else "#1b202c"
                draw.rectangle((left + tile_x, preview_top + tile_y,
                                left + tile_x + 15, preview_top + tile_y + 15), fill=shade)
        with Image.open(entry["path"]) as original:
            sample_image = original.convert("RGBA")
        scale = min(PREVIEW / sample_image.width, PREVIEW / sample_image.height)
        is_celestial = any(word in entry["Section"].lower() for word in ("celestial", "planet"))
        if not is_celestial and scale >= 1:
            scale = max(1, int(scale))
        resized = sample_image.resize((max(1, round(sample_image.width * scale)),
                                       max(1, round(sample_image.height * scale))),
                                      Image.Resampling.LANCZOS if is_celestial else Image.Resampling.NEAREST)
        board.paste(resized, (left + (PREVIEW - resized.width) // 2,
                             preview_top + (PREVIEW - resized.height) // 2), resized)
        sample_image.close()
        resized.close()
        text_y = top + PREVIEW + 32
        text_y = _lines(draw, x + 16, text_y, entry["name_lines"], fonts["name"], TEXT, 24)
        text_y = _lines(draw, x + 16, text_y, entry["detail_lines"], fonts["detail"], MUTED, 19)
        text_y += 8
        for index, color in enumerate(entry.get("Colors") or []):
            color_x = x + 16 + index % 12 * 20
            color_y = text_y + index // 12 * 24
            draw.rectangle((color_x, color_y, color_x + 17, color_y + 17),
                           fill=ImageColor.getrgb(color)[:3])
        text_y += entry["palette_rows"] * 24 + 4
        _lines(draw, x + 16, text_y, entry["source_lines"], fonts["source"], MUTED, 15)

    _lines(draw, MARGIN, y, footer, fonts["detail"], MUTED, 20)
    output = Path(output)
    output.parent.mkdir(parents=True, exist_ok=True)
    board.save(output, format="PNG")
    board.close()
    return width, height
