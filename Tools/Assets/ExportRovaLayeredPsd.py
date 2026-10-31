"""Stack the existing Rova PNG frames as pixel-exact layers in individual PSDs.

Requires Pillow and numpy. No drawing, resampling, or palette conversion occurs.
The small PSD writer uses Adobe's documented RGB/8-bit/RLE format. Verification
uses Pillow's separate PSD parser and PackBits decoder for every layer/channel.
"""
from pathlib import Path
import argparse
import hashlib
import json
import re
import struct
import zipfile

import numpy as np
from PIL import Image, ImageCms


def pack(fmt, *values):
    return struct.pack('>' + fmt, *values)


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def sized(data):
    return pack('I', len(data)) + data


def resource(identifier, data):
    return b'8BIM' + pack('H', identifier) + b'\0\0' + sized(data) + b'\0' * (len(data) % 2)


def channel_rle(values):
    """Literal PackBits rows, using a legal no-op for even channel alignment."""
    rows = []
    for row in values:
        raw = row.tobytes()
        rows.append(b''.join(bytes([len(raw[i:i+128]) - 1]) + raw[i:i+128]
                             for i in range(0, len(raw), 128)))
    if sum(map(len, rows)) % 2:
        rows[-1] += b'\x80'
    return pack('H', 1) + b''.join(pack('H', len(row)) for row in rows) + b''.join(rows)


def write_psd(path, top_layers, composite):
    height, width = composite.shape[:2]
    # PSD records are stored bottom-to-top. UI order is Palette, Frame 01, 02...
    stored_layers = list(reversed(top_layers))
    records, pixels = [], []
    for name, image, visible in stored_layers:
        assert image.shape == composite.shape
        channels = [channel_rle(image[..., i]) for i in range(4)]
        name_bytes = name.encode('ascii')
        pascal = bytes([len(name_bytes)]) + name_bytes
        pascal += b'\0' * (-len(pascal) % 4)
        extra = pack('II', 0, 0) + pascal
        record = pack('iiiiH', 0, 0, height, width, 4)
        record += b''.join(pack('hI', channel, len(data))
                           for channel, data in zip([0, 1, 2, -1], channels))
        record += b'8BIMnorm' + bytes([255, 0, 0 if visible else 2, 0]) + sized(extra)
        records.append(record)
        pixels.extend(channels)
    layer_info = pack('h', -len(stored_layers)) + b''.join(records) + b''.join(pixels)
    layer_info += b'\0' * (len(layer_info) % 2)
    layer_section = sized(layer_info) + pack('I', 0)
    icc = ImageCms.ImageCmsProfile(ImageCms.createProfile('sRGB')).tobytes()
    resources = resource(1039, icc)
    resources += resource(1005, pack('IHHIHH', 72 << 16, 1, 1, 72 << 16, 1, 1))
    header = b'8BPS' + pack('H', 1) + bytes(6) + pack('HIIHH', 4, height, width, 8, 3)
    merged = pack('H', 0) + b''.join(composite[..., i].tobytes() for i in range(4))
    path.write_bytes(header + pack('I', 0) + sized(resources) + sized(layer_section) + merged)


def verify_psd(path, top_layers, composite):
    """Decode the actual PSD, independent of the channel-writing routine."""
    data = path.read_bytes()
    with Image.open(path) as psd:
        assert psd.format == 'PSD' and psd.mode == 'RGBA'
        assert psd.size == (composite.shape[1], composite.shape[0])
        assert np.array_equal(np.array(psd), composite), f'Merged preview mismatch: {path.name}'
        decoded_layers = psd.layers
        base = psd._layers_position
        assert len(decoded_layers) == len(top_layers)
        for decoded, expected in zip(decoded_layers, reversed(top_layers)):
            name, mode, bbox, tiles = decoded
            expected_name, expected_pixels, _ = expected
            assert name == expected_name and mode == 'RGBA', (name, expected_name, mode)
            assert bbox == (0, 0, psd.width, psd.height)
            assert len(tiles) == 4
            channels = []
            for tile in tiles:
                assert tile.codec_name == 'packbits'
                channel = Image.frombytes('L', psd.size, data[base + tile.offset:], 'packbits', 'L')
                channels.append(np.array(channel))
            decoded_pixels = np.stack(channels, axis=-1)
            assert np.array_equal(decoded_pixels, expected_pixels), f'Pixel mismatch: {path.name}/{name}'

    # Verify every visibility flag and the merged-alpha layer count.
    offset = 26
    for _ in range(2):
        length = struct.unpack_from('>I', data, offset)[0]
        offset += 4 + length
    section_length, layer_length = struct.unpack_from('>II', data, offset)
    offset += 8
    assert struct.unpack_from('>h', data, offset)[0] == -len(top_layers)
    offset += 2
    for _, _, visible in reversed(top_layers):
        channels = struct.unpack_from('>H', data, offset + 16)[0]
        offset += 18 + channels * 6
        assert data[offset:offset+8] == b'8BIMnorm'
        assert data[offset+8] == 255
        assert bool(data[offset+10] & 2) == (not visible)
        extra_length = struct.unpack_from('>I', data, offset + 12)[0]
        offset += 16 + extra_length
    return len(top_layers)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--report', required=True, type=Path)
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[2]
    ruby = repo / 'Items/Ruby'
    guide = (repo / 'Learning/RovaSpriteSheets.txt').read_text(encoding='utf-8')
    pattern = re.compile(r'^(\d+)\.png = (.*?) \| (\d+) frames \| (\d+) x (\d+) px \| (\d+) ms \| origin \[(\d+), (\d+)\]', re.M)
    entries = []
    for number, name, count, width, height, duration, ox, oy in pattern.findall(guide):
        entries.append(dict(number=int(number), name=name, frames=int(count),
                            width=int(width), height=int(height), duration_ms=int(duration),
                            origin=[int(ox), int(oy)]))
    assert [e['number'] for e in entries] == list(range(1, 13)) + [15]
    args.output.mkdir(parents=True, exist_ok=True)
    args.report.mkdir(parents=True, exist_ok=True)
    source_hashes = {str(ruby / f"{e['number']}.png"): sha256(ruby / f"{e['number']}.png") for e in entries}
    for entry in entries:
        target = args.output / f"{entry['number']}.psd"
        assert not target.exists(), f'Preserving existing editable document: {target}'
    report, layer_count = [], 0
    for entry in entries:
        number, count, width, height = (entry[k] for k in ('number', 'frames', 'width', 'height'))
        source = ruby / f'{number}.png'
        sheet = np.array(Image.open(source).convert('RGBA'))
        assert sheet.shape == (count * height, width + 5, 4), (number, sheet.shape)
        sprite_frames = sheet[:, :width].reshape(count, height, width, 4)
        gutter = sheet[:, width:]
        used_rows = np.where(np.any(gutter[..., 3] > 0, axis=1))[0]
        palette_height = int(used_rows.max()) + 1 if len(used_rows) else 0
        canvas_height = max(height, palette_height)
        canvas_width = width + 5
        palette = np.zeros((canvas_height, canvas_width, 4), np.uint8)
        palette[:palette_height, width:] = gutter[:palette_height]
        layers = [('Palette', palette, False)]
        frames_for_preview = []
        for index, frame in enumerate(sprite_frames):
            canvas = np.zeros_like(palette)
            canvas[:height, :width] = frame
            layers.append((f'Frame {index+1:02d} ({entry["duration_ms"]} ms)', canvas, index == 0))
            frames_for_preview.append(canvas)
        path = args.output / f'{number}.psd'
        write_psd(path, layers, frames_for_preview[0])
        layer_count += verify_psd(path, layers, frames_for_preview[0])
        entry.update(psd=path.name, canvas_size=[canvas_width, canvas_height],
                     sprite_offset=[0, 0], source_sha256=sha256(source), psd_sha256=sha256(path),
                     layer_order_top_to_bottom=[layer[0] for layer in layers],
                     visible_on_open=layers[1][0])
        report.append(entry)
        print(f'PASS {path.name}: {count} exact frame layers + hidden palette; canvas {canvas_width}x{canvas_height}; only frame 01 visible.', flush=True)

    readme = '''ROVA FRAMES FOR CLIP STUDIO PAINT

Open one of the numbered PSDs using File > Open. Each PSD corresponds to the
same numbered PNG in Items/Ruby. Each original frame is a separate raster layer,
aligned at the same canvas position. Nothing has been rescaled or repainted.

Frame 01 is visible when the document opens. In the Layer palette, switch its
eye icon off and switch on Frame 02, then continue through the numbered layers.
Keep one frame visible at a time to inspect the animation. Zoom in with the
editor's view controls; the pixels remain at their original resolution.

The palette has its own hidden layer named Palette. Show it whenever you need
to pick colors. It stays out of the frame layers. The canvas includes the
original narrow palette margin; a few tiny sprites need extra empty height to
fit their swatches. The actual sprite pixels and alignment are unchanged.

These PSDs contain stacked frame layers. For timed playback in Clip Studio,
create a timeline and animation folder, then put the numbered frame layers in
that animation folder and assign them as cels. Keep Palette outside it. Save
your working document as .clip once you have added Clip Studio timeline data.
Original timing: sheets 3 and 4 use 80 ms per frame; all other sheets use 200 ms.

Files 6-12 remain the seven individual comet pieces. There are no extra orbit
animations. Files 13 and 14 remain absent. File 15 is the separate outer rings.

Official Clip Studio references:
https://help.clip-studio.com/en-us/manual_en/210_file/Open_file.htm
https://help.clip-studio.com/en-us/manual_en/600_animation/Animation_folders_and_cels.htm

The source PNGs in Items/Ruby are unchanged. All PSD frame pixels and palettes
were decoded with Pillow and checked byte-for-byte against those source PNGs.
The files have not been opened in Clip Studio Paint during export.
'''
    (args.output / 'ReadMe.txt').write_text(readme, encoding='utf-8')
    (args.output / 'FrameMap.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    archive = args.output / 'RovaClipStudioLayers.zip'
    archive_sources = [args.output / f"{e['number']}.psd" for e in entries]
    archive_sources += [args.output / 'ReadMe.txt', args.output / 'FrameMap.json']
    with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED) as z:
        for path in archive_sources:
            z.write(path, path.name)
    with zipfile.ZipFile(archive) as z:
        assert z.testzip() is None
        for path in archive_sources:
            assert z.read(path.name) == path.read_bytes()
    assert source_hashes == {path: sha256(Path(path)) for path in source_hashes}
    validation = dict(documents=len(entries), animation_frames=sum(e['frames'] for e in entries),
                      verified_layers=layer_count, source_pngs_unchanged=True,
                      verification='Pillow PSD parser, per-channel PackBits decode, merged-image readback, visibility flags, exact source-pixel comparison, ZIP CRC/content readback.',
                      clip_studio_open_test=False, archive=str(archive), archive_bytes=archive.stat().st_size,
                      archive_sha256=sha256(archive))
    (args.report / 'Validation.json').write_text(json.dumps(validation, indent=2), encoding='utf-8')
    (args.report / 'ExportLog.txt').write_text('Optional psd-tools package was unavailable from the configured package index.\nUsed the self-contained Adobe PSD writer and independent Pillow decoder instead.\n' + json.dumps(validation, indent=2), encoding='utf-8')
    print(json.dumps(validation, indent=2))


if __name__ == '__main__':
    main()
