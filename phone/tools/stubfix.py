#!/usr/bin/env python3
# stubfix.py LOG STUBS: takes out of STUBS (a Stubs.g.cs) the stubs of members now written by hand, as the C# compiler
# names them in LOG: a member defined twice (the stub's line), or an explicit interface implementation written twice
# (named by its type's line in our own file). Exit status 1 when nothing was found to take out.
import re, sys
log, stubs = sys.argv[1], sys.argv[2]
lines = open(stubs, encoding='utf-8').read().split('\n')
drop = set()
for m in re.finditer(r'Stubs\.g\.cs\((\d+),\d+\): error CS(0111|0102|0082|0542|0557)', open(log, encoding='utf-8', errors='replace').read()):
    drop.add(int(m.group(1)) - 1)
for m in re.finditer(r"^(.*?\.cs)\((\d+),\d+\): error CS8646: '([^']+)'", open(log, encoding='utf-8', errors='replace').read(), re.M):
    src, ln, member = m.group(1), int(m.group(2)), m.group(3)
    try:
        ours = open(src, encoding='utf-8').read().split('\n')
    except OSError:
        continue
    # the type the member is in: the nearest class or struct above it that is still open
    tname = None
    depth = 0
    for k in range(ln - 1, -1, -1):
        l = ours[k]
        depth += l.count('}') - l.count('{')
        t = re.search(r'\b(class|struct)\s+(\w+)', l)
        if t and depth < 0:
            tname = t.group(2)
            break
        if t and k == ln - 1:
            tname = t.group(2)
            break
    if not tname:
        continue
    name = member.split('(')[0]
    key = name.rsplit('.', 1)[-1].split('[')[0]
    iface = re.split(r'[<.]', name)[0]
    i = 0
    while i < len(lines):
        if re.search(r'partial (class|struct) ' + re.escape(tname) + r'\b', lines[i]):
            depth = lines[i].count('{') - lines[i].count('}')
            j = i + 1
            while j < len(lines) and depth > 0:
                l = lines[j]
                if depth == 1 and 'Phone.Stub]' in l and ('.' + iface) in l and re.search(r'\.' + re.escape(key) + r'\b', l) and 'Stub] public' not in l and 'Stub] protected' not in l and 'Stub] internal' not in l:
                    drop.add(j)
                depth += l.count('{') - l.count('}')
                j += 1
            i = j
        else:
            i += 1
if not drop:
    sys.exit(1)
open(stubs, 'w', encoding='utf-8').write('\n'.join(l for i, l in enumerate(lines) if i not in drop))
print(f"stubfix: took {len(drop)} stubs out of {stubs}", file=sys.stderr)
