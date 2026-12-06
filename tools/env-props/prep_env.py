"""Prepare the env_model packs for Unity (data only: reads the extracted archives, writes a staging tree).

usage: python -P -E prep_env.py <src_root> <out_root>
 - GLB -> OBJ (positions, normals, uv0; node transforms baked; glTF V flipped to OBJ convention)
 - textures resized to a per-pack budget; HDRP mask map = R metallic, G occlusion, B 1 (detail mask), A smoothness
"""
import json, os, shutil, struct, sys
import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None
SRC, OUT = sys.argv[1], sys.argv[2]

# ---------------------------------------------------------------- GLB -> OBJ
CT = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


def read_glb(path):
    data = open(path, 'rb').read()
    clen = struct.unpack_from('<I', data, 12)[0]
    j = json.loads(data[20:20 + clen])
    off = 20 + clen
    blen = struct.unpack_from('<I', data, off)[0]
    binchunk = data[off + 8: off + 8 + blen]
    return j, binchunk


def accessor(j, b, i):
    a = j['accessors'][i]
    bv = j['bufferViews'][a['bufferView']]
    dt = np.dtype(CT[a['componentType']])
    n = NC[a['type']]
    start = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
    stride = bv.get('byteStride', 0)
    if stride and stride != dt.itemsize * n:
        rows = [np.frombuffer(b, dt, n, start + k * stride) for k in range(a['count'])]
        arr = np.stack(rows)
    else:
        arr = np.frombuffer(b, dt, a['count'] * n, start).reshape(a['count'], n)
    if a.get('normalized'):
        arr = arr.astype(np.float32) / np.iinfo(dt).max
    return arr.astype(np.float64) if dt == np.float32 else arr


def node_matrix(n):
    if 'matrix' in n:
        return np.array(n['matrix'], dtype=np.float64).reshape(4, 4).T
    t = np.array(n.get('translation', [0, 0, 0]), dtype=np.float64)
    x, y, z, w = n.get('rotation', [0, 0, 0, 1])
    s = np.array(n.get('scale', [1, 1, 1]), dtype=np.float64)
    r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    m = np.eye(4)
    m[:3, :3] = r * s
    m[:3, 3] = t
    return m


def glb_to_obj(path, out_obj, mat_name):
    j, b = read_glb(path)
    scene = j['scenes'][j.get('scene', 0)]
    lines = [f'# converted from {os.path.basename(path)}', f'mtllib {os.path.splitext(os.path.basename(out_obj))[0]}.mtl']
    vbase = 0
    report = []

    def walk(ni, parent):
        nonlocal vbase
        n = j['nodes'][ni]
        m = parent @ node_matrix(n)
        if 'mesh' in n:
            mesh = j['meshes'][n['mesh']]
            for pi, p in enumerate(mesh['primitives']):
                pos = accessor(j, b, p['attributes']['POSITION'])
                nrm = accessor(j, b, p['attributes']['NORMAL']) if 'NORMAL' in p['attributes'] else None
                # the UV set the material's textures use (BrokenPillars maps them through TEXCOORD_1)
                mat = j.get('materials', [{}])[p['material']] if 'material' in p else {}
                uvset = f"TEXCOORD_{mat.get('pbrMetallicRoughness', {}).get('baseColorTexture', {}).get('texCoord', 0)}"
                uv = accessor(j, b, p['attributes'][uvset]) if uvset in p['attributes'] else None
                idx = accessor(j, b, p['indices']).reshape(-1) if 'indices' in p else np.arange(len(pos))
                pw = (np.c_[pos, np.ones(len(pos))] @ m.T)[:, :3]
                name = (n.get('name') or mesh.get('name') or f'mesh{n["mesh"]}').replace(' ', '_')
                lines.append(f'o {name}_{pi}')
                lines.extend(f'v {x:.6f} {y:.6f} {z:.6f}' for x, y, z in pw)
                if nrm is not None:
                    nm = np.linalg.inv(m[:3, :3]).T
                    nw = nrm @ nm.T
                    nw /= np.maximum(np.linalg.norm(nw, axis=1, keepdims=True), 1e-9)
                    lines.extend(f'vn {x:.5f} {y:.5f} {z:.5f}' for x, y, z in nw)
                if uv is not None:
                    lines.extend(f'vt {u:.6f} {1.0 - v:.6f}' for u, v in uv)
                lines.append(f'usemtl {mat_name}')
                tri = idx.reshape(-1, 3) + vbase + 1
                if np.linalg.det(m[:3, :3]) < 0:   # a mirroring node turns the faces inside out: keep them facing outwards
                    tri = tri[:, [0, 2, 1]]
                if nrm is not None and uv is not None:
                    lines.extend(f'f {a}/{a}/{a} {c}/{c}/{c} {d}/{d}/{d}' for a, c, d in tri)
                else:
                    lines.extend(f'f {a} {c} {d}' for a, c, d in tri)
                vbase += len(pos)
                lo, hi = pw.min(0), pw.max(0)
                report.append(f'{name}_{pi}: uv={uvset} verts={len(pos)} tris={len(tri)} size={np.round(hi - lo, 2).tolist()} min={np.round(lo, 2).tolist()}')
        for c in n.get('children', []):
            walk(c, m)

    for ni in scene['nodes']:
        walk(ni, np.eye(4))
    with open(out_obj, 'w', newline='\n') as f:
        f.write('\n'.join(lines) + '\n')
    with open(os.path.splitext(out_obj)[0] + '.mtl', 'w', newline='\n') as f:
        f.write(f'newmtl {mat_name}\nKd 1 1 1\n')
    return report


# ---------------------------------------------------------------- textures
def load(path, mode):
    return Image.open(path).convert(mode)


def fit(im, size):
    return im if im.size[0] <= size else im.resize((size, size), Image.LANCZOS)


def save_color(path_in, out, size, alpha_path=None):
    im = load(path_in, 'RGB')
    if alpha_path:
        a = fit(load(alpha_path, 'L'), size)
        im = fit(im, size)
        im.putalpha(a.resize(im.size, Image.LANCZOS))
        im.save(out + '.png', optimize=True)
        return
    fit(im, size).save(out + '.jpg', quality=92, subsampling=0)


def save_normal(path_in, out, size):
    fit(load(path_in, 'RGB'), size).save(out + '.png', optimize=True)


def chan(path, size, default, channel=0):
    if path is None:
        return Image.new('L', (size, size), default)
    im = Image.open(path)
    im = im.getchannel(channel) if im.mode in ('RGB', 'RGBA') else im.convert('L')
    return fit(im, size)


def save_mask(out, size, metal=None, ao=None, rough=None, metal_c=0, ao_c=255, smooth_c=64, metal_ch=0, ao_ch=0, rough_ch=0):
    m = chan(metal, size, metal_c, metal_ch)
    o = chan(ao, size, ao_c, ao_ch)
    if rough is None:
        s = Image.new('L', m.size, smooth_c)
    else:
        s = Image.eval(chan(rough, size, 0, rough_ch), lambda v: 255 - v)
    sz = max(m.size[0], o.size[0], s.size[0])
    m, o, s = (x.resize((sz, sz), Image.LANCZOS) if x.size[0] != sz else x for x in (m, o, s))
    Image.merge('RGBA', (m, o, Image.new('L', (sz, sz), 255), s)).save(out + '.png', optimize=True)


def pack(name):
    d = os.path.join(OUT, name)
    os.makedirs(os.path.join(d, 'Textures'), exist_ok=True)
    return d


def T(src_pack, f):
    return os.path.join(SRC, src_pack, 'textures', f)


log = []

# Crate
d = pack('Crate'); s = 'aaa-crate-finished'
shutil.copy(os.path.join(SRC, s, 'source', 'AAA Crate Finished.fbx'), os.path.join(d, 'Crate.fbx'))
save_color(T(s, 'AAA_LowPoly_initialShadingGroup_BaseColor.png'), os.path.join(d, 'Textures', 'Crate_BaseColor'), 1024)
save_normal(T(s, 'AAA_LowPoly_initialShadingGroup_Normal.png'), os.path.join(d, 'Textures', 'Crate_Normal'), 1024)
save_mask(os.path.join(d, 'Textures', 'Crate_Mask'), 1024, metal=T(s, 'AAA_LowPoly_initialShadingGroup_Metallic.png'), rough=T(s, 'AAA_LowPoly_initialShadingGroup_Roughness.png'))

# Abandoned shop
d = pack('AbandonedShop'); s = 'abandoned-building-shop-old-house'
shutil.copy(os.path.join(SRC, s, 'source', 'model.fbx'), os.path.join(d, 'AbandonedShop.fbx'))
for m in ['environments', 'irons', 'roof', 'wall', 'woods', 'tiles', 'glass', 'ground']:
    tx = lambda kind: (T(s, f'{m}_{kind}.png') if os.path.exists(T(s, f'{m}_{kind}.png')) else None)
    diffuse = tx('painted_diffuse') or tx('diffuse')
    save_color(diffuse, os.path.join(d, 'Textures', f'{m}_BaseColor'), 2048, alpha_path=tx('alpha'))
    if tx('normal'):
        save_normal(tx('normal'), os.path.join(d, 'Textures', f'{m}_Normal'), 2048)
    save_mask(os.path.join(d, 'Textures', f'{m}_Mask'), 2048, metal=tx('metalness'), ao=tx('ao'), rough=tx('roughness'))

# Metal / concrete fences
d = pack('DesertFences'); s = 'fences-concretes-metal-desert-old-pack'
shutil.copy(os.path.join(SRC, s, 'source', 'collect.fbx'), os.path.join(d, 'DesertFences.fbx'))
for i in range(1, 6):
    save_color(T(s, f'fence{i}_diffuse.png'), os.path.join(d, 'Textures', f'fence{i}_BaseColor'), 1024)
    save_normal(T(s, f'fence{i}_normal.png'), os.path.join(d, 'Textures', f'fence{i}_Normal'), 1024)
    ao = T(s, f'fence{i}_ao.png') if i != 4 else T(s, 'fence4_a0.png')
    save_mask(os.path.join(d, 'Textures', f'fence{i}_Mask'), 1024, ao=ao, metal_c=60, smooth_c=70)

# Concrete barriers
d = pack('ConcreteBarriers'); s = 'low-concretes-fences-pack'
shutil.copy(os.path.join(SRC, s, 'source', 'Concretes.fbx'), os.path.join(d, 'ConcreteBarriers.fbx'))
for i in range(1, 15):
    save_color(T(s, f'var{i}_desert_pbr_diffuse.png'), os.path.join(d, 'Textures', f'var{i}_BaseColor'), 1024)
    save_normal(T(s, f'var{i}_desert_pbr_normal.png'), os.path.join(d, 'Textures', f'var{i}_Normal'), 1024)
    save_mask(os.path.join(d, 'Textures', f'var{i}_Mask'), 1024, ao=T(s, f'var{i}_AO_special_ao.png'), rough=T(s, f'var{i}_desert_pbr_roughness.png'))

# Hut
d = pack('Hut'); s = 'hut-gameready-realistic-fbx'
shutil.copy(os.path.join(SRC, s, 'source', 'hut.fbx'), os.path.join(d, 'Hut.fbx'))
save_color(T(s, 'bake_diffuse.png'), os.path.join(d, 'Textures', 'Hut_BaseColor'), 2048)
save_normal(T(s, 'bake_normal.png'), os.path.join(d, 'Textures', 'Hut_Normal'), 2048)
save_mask(os.path.join(d, 'Textures', 'Hut_Mask'), 2048, metal=T(s, 'bake_metal.png'), rough=T(s, 'bake_rough.png'))

# Watchtower (ORM: R occlusion, G roughness, B metallic)
d = pack('Watchtower'); s = 'watchtower'
shutil.copy(os.path.join(SRC, s, 'source', 'Watchtower.fbx'), os.path.join(d, 'Watchtower.fbx'))
save_color(T(s, 'Watchtower_BaseColor_Utility_-_sRGB_-_Text.png'), os.path.join(d, 'Textures', 'Watchtower_BaseColor'), 2048)
save_normal(T(s, 'Watchtower_Normal_Utility_-_Raw.png'), os.path.join(d, 'Textures', 'Watchtower_Normal'), 2048)
orm = T(s, 'Watchtower_OcclusionRoughnessMetallic_Util.png')
save_mask(os.path.join(d, 'Textures', 'Watchtower_Mask'), 2048, metal=orm, metal_ch=2, ao=orm, ao_ch=0, rough=orm, rough_ch=1)

# GLB packs (glTF metallicRoughness: G roughness, B metallic, shipped as separate channel files)
for name, s, glb, prefix in [
    ('RustyHouseA', 'old-house-with-rusty-roof-3d-model-free', 'e2ff84aa-7053-4e4df4b.glb', 'dilapidated_wooden_house_3d_model'),
    ('RustyStiltHouse', 'old-rusty-roof-house-3d-model-free', '08eae399-2a02cdc5.glb', 'wooden_stilt_house_3d_model'),
    ('RustyHouseB', 'rusty-roof-house-3d-model-free', '061da3ff-bec8ab198d14e3.glb', 'rustic_wooden_house_3d_model'),
]:
    d = pack(name)
    log += [name] + glb_to_obj(os.path.join(SRC, s, 'source', glb), os.path.join(d, name + '.obj'), name)
    save_color(T(s, f'{prefix}_basecolor_1.jpeg'), os.path.join(d, 'Textures', f'{name}_BaseColor'), 2048)
    save_normal(T(s, f'{prefix}_normal_0.jpeg'), os.path.join(d, 'Textures', f'{name}_Normal'), 2048)
    save_mask(os.path.join(d, 'Textures', f'{name}_Mask'), 2048, metal=T(s, f'{prefix}_rm_2@channels=B.jpeg'), rough=T(s, f'{prefix}_rm_2@channels=G.jpeg'))

d = pack('BrokenPillars'); s = 'realistic-broken-pillars'
log += ['BrokenPillars'] + glb_to_obj(os.path.join(SRC, s, 'source', 'Untitled.glb'), os.path.join(d, 'BrokenPillars.obj'), 'BrokenPillars')
save_color(T(s, 'bake_diffuse_1.jpeg'), os.path.join(d, 'Textures', 'BrokenPillars_BaseColor'), 2048)
save_normal(T(s, 'bake_normal_0.jpeg'), os.path.join(d, 'Textures', 'BrokenPillars_Normal'), 2048)
save_mask(os.path.join(d, 'Textures', 'BrokenPillars_Mask'), 2048, metal=T(s, 'bake_metal-bake_rough_2@channels=B.jpeg'), rough=T(s, 'bake_metal-bake_rough_2@channels=G.jpeg'))

print('\n'.join(log))
