"""Adds pictures of what can be placed outside to Data/pictures.bin. Run: python -X utf8 -I pictures.py (MAPMAKER_CACHE: a folder for models)"""
import os, struct, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__)); DATA = HERE + '/../../Data'
folder = os.environ['MAPMAKER_CACHE']


def read(path):
    data, at, found = open(path, 'rb').read(), 8, {}
    for _ in range(struct.unpack_from('<i', data, 4)[0]):
        n = data[at]
        start, length = struct.unpack_from('<ii', data, at + 1 + n)
        found[data[at + 1:at + 1 + n].decode()] = data[start:start + length]
        at += 9 + n
    return found


if __name__ == '__main__':
    lines = open(DATA + '/outside.tsv', encoding='utf-8').read().replace('\r', '').rstrip('\n').split('\n')
    some, out = folder + '/outside.tsv', folder + '/outside.bin'
    open(some, 'w', encoding='utf-8').write('\n'.join(lines))
    subprocess.run([sys.executable, '-X', 'utf8', '-I', HERE + '/../catalog/pictures.py', '--catalog', some, '--out', out], check=True)
    sys.path.insert(0, HERE + '/../catalog')
    from pictures import write
    write(DATA + '/pictures.bin', {**read(DATA + '/pictures.bin'), **read(out)})
