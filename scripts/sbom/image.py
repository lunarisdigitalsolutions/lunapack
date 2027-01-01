from pathlib import Path
import re
import sys

from bom import component, merge, prop, read, save, subset
from packages import verify_native


def image_inventory(raw, image, native, version, destination):
    digest = image.split('@')[-1]
    root = raw['metadata']['component']
    if root['name'] != image or not re.fullmatch('sha256:[0-9a-f]{64}', digest):
        raise ValueError('Image digest mismatch')
    if not any(c.get('purl', '').startswith('pkg:deb/') for c in raw['components']):
        raise ValueError('Missing Ubuntu package inventory')
    # Rebuild the Trivy graph as 1.6, retaining distro and source package properties.
    os_bom = subset(raw, component('image-filesystem', digest), lambda c: True)
    path = destination.parent / 'image-filesystem.cdx.json'
    save(path, os_bom)
    bom = native / 'bom.cdx.json'
    verify_native(read(bom), 'linux-x64', version, (native / 'luna').read_bytes())
    root['properties'] = [prop('image', image)]
    root['version'] = version
    root['hashes'] = [{'alg': 'SHA-256', 'content': digest.split(':')[1]}]
    merge(root, [path, bom], destination)
    path.unlink()


if __name__ == '__main__':
    image_inventory(read(sys.argv[1]), sys.argv[2], Path('release-staging/packages/native/linux-x64'),
                    sys.argv[3], Path('sbom/production/image.cdx.json'))
