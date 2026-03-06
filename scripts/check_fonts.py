import struct, os

def get_font_family_name(path):
    with open(path, 'rb') as f:
        f.read(4)
        numTables = struct.unpack('>H', f.read(2))[0]
        f.read(6)
        name_offset = 0
        for _ in range(numTables):
            tag = f.read(4).decode('ascii', errors='replace')
            f.read(4)
            offset = struct.unpack('>I', f.read(4))[0]
            length = struct.unpack('>I', f.read(4))[0]
            if tag == 'name':
                name_offset = offset
                break
        if not name_offset:
            return 'NOT FOUND'
        f.seek(name_offset)
        struct.unpack('>H', f.read(2))[0]
        count = struct.unpack('>H', f.read(2))[0]
        stringOffset = struct.unpack('>H', f.read(2))[0]
        result = []
        for _ in range(count):
            pID = struct.unpack('>H', f.read(2))[0]
            eID = struct.unpack('>H', f.read(2))[0]
            lID = struct.unpack('>H', f.read(2))[0]
            nID = struct.unpack('>H', f.read(2))[0]
            sl = struct.unpack('>H', f.read(2))[0]
            so = struct.unpack('>H', f.read(2))[0]
            if nID == 1 and pID == 3 and lID == 1033:
                pos = f.tell()
                f.seek(name_offset + stringOffset + so)
                result.append(f.read(sl).decode('utf-16-be', errors='replace'))
                f.seek(pos)
        return result[0] if result else 'NOT FOUND'

d = 'src/Kanakkupilla.UI/Assets/Fonts'
for fn in sorted(os.listdir(d)):
    if fn.endswith('.ttf'):
        name = get_font_family_name(os.path.join(d, fn))
        print(f"{fn} => '{name}'")

