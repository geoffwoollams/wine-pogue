#!/usr/bin/env python3
"""Collect the constants Windows' own statics answer (strings and numbers), from scripts/winrt-difftest.py's cache of
Windows' results, into scripts/winrt-constants.tsv: class, property getter, value. winrt-statics-gen.py gives the
statics-only classes these values (CodecSubtypes' GUID strings, H264ProfileIds' numbers, ...).

Usage: winrt-constants.py [DIFFTEST_CACHE_DIR] > scripts/winrt-constants.tsv
"""
import json, os, re, sys

HERE = os.path.dirname(os.path.abspath(__file__))
cache = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, '..', 'build', 'compare', 'difftest', 'cache')
NUMBER = re.compile(r'^-?(0|[1-9][0-9]{0,18})$')
STRING = re.compile(r'^"((?:[^"\\]|\\.)*)"$')
out = {}
for f in sorted(os.listdir(cache)):
    if not f.endswith('.json'): continue
    try: data = json.load(open(os.path.join(cache, f)))
    except Exception: continue
    for cls, lines in data.items():
        if cls == 'key' or not lines: continue
        statics = None
        for l in lines:
            m = re.match(r'^s (\S+): (yes|no)$', l)
            if m:
                statics = m.group(1) if m.group(2) == 'yes' else None
                continue
            if l.startswith('i ') or l.startswith('activate'): statics = None
            m = re.match(r'^  (\S+)\.([A-Za-z0-9_]+) = (.*)$', l)
            if not statics or not m or m.group(1) != statics: continue
            value = m.group(3)
            if not (NUMBER.match(value) or STRING.match(value)): continue
            out[(cls, 'get_' + m.group(2))] = value
sys.stdout.write('# class\tgetter\tvalue (Windows\' own statics, by scripts/winrt-constants.py)\n')
for (cls, getter), value in sorted(out.items()):
    sys.stdout.write('%s\t%s\t%s\n' % (cls, getter, value))
