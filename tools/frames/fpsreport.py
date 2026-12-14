"""Counts held frames in framegaps.py recordings: python fpsreport.py <folder> <tag> [tag ...]

For each fps-<tag>-<kind>.csv in the folder (kind: slide, open1-3, close1-3 for the folder, show1-N and
hide1-N for the Launchpad itself), takes the motion (the longest run of updates covering 20,000 pixels
or more, ending at a pause of 80 ms) and reports how many updates it had, how long it lasted, the median
gap, and the held frames: gaps over 12.5 ms on this 120 Hz screen where the recorder didn't fold updates
together itself. Where folderrun.ps1 noted when the action was sent (at-<tag>-<kind>.txt), also how long
the first change on screen took. With --where, also when in the motion each held frame fell. A last line
per tag adds up the shows and the hides.
"""
import csv, os, re, statistics, sys

def motion(path, after=None):
    rows = [(float(r['present_ms']), int(r['frames']), int(r['area'])) for r in csv.DictReader(open(path))]
    # Only what came after the action: a folder opens as the button is let go, after the icon darkened under the press.
    big = [r for r in rows[1:] if (r[2] >= 20000 or r[2] < 0) and (after is None or r[0] >= after)]
    if len(big) < 3: return None
    runs = [[big[0]]]
    for r in big[1:]:
        if r[0] - runs[-1][-1][0] > 80: runs.append([r])
        else: runs[-1].append(r)
    return max(runs, key=len)

ORDER = {'slide': 0, 'open': 1, 'close': 2, 'show': 3, 'hide': 4}

def kinds(folder, tag):
    found = []
    for name in os.listdir(folder):
        m = re.fullmatch(r'fps-%s-([a-z]+)(\d*)\.csv' % re.escape(tag), name)
        if m and m.group(1) in ORDER: found.append((ORDER[m.group(1)], int(m.group(2) or 0), m.group(1) + m.group(2)))
    return [k for _, _, k in sorted(found)]

def main():
    args = [a for a in sys.argv[1:] if a != '--where']
    where = '--where' in sys.argv
    folder, tags = args[0], args[1:]
    for tag in tags:
        totals = {}
        for kind in kinds(folder, tag):
            p = os.path.join(folder, 'fps-%s-%s.csv' % (tag, kind))
            at = os.path.join(folder, 'at-%s-%s.txt' % (tag, kind))
            sent = float(open(at).read().strip()) if os.path.exists(at) else None
            run = motion(p, sent)
            if not run: print('%-12s %-7s too few updates' % (tag, kind)); continue
            gaps = [b[0] - a[0] for a, b in zip(run, run[1:])]
            missed = sum(1 for r in run[1:] if r[1] > 1)
            held = [(round(b[0] - a[0], 1), round(b[0] - run[0][0])) for a, b in zip(run, run[1:]) if b[0] - a[0] > 12.5 and b[1] == 1]
            line = '%-12s %-7s %3d updates in %4.0f ms, median %4.1f ms, held %2d %s' % (
                tag, kind, len(run), run[-1][0] - run[0][0], statistics.median(gaps) if gaps else 0, len(held), [h[0] for h in held][:12])
            first = None
            if sent is not None:
                first = run[0][0] - sent
                line += ', first change %3.0f ms after the action' % first
            if missed: line += ', tool missed %d' % missed
            if where and held: line += ', at ' + ' '.join('%d' % h[1] for h in held) + ' ms'
            print(line)
            group = re.match(r'[a-z]+', kind).group(0)
            t = totals.setdefault(group, {'n': 0, 'clean': 0, 'held': 0, 'first': []})
            t['n'] += 1
            t['clean'] += not held
            t['held'] += len(held)
            if first is not None: t['first'].append(first)
        for group in ('show', 'hide'):
            if group in totals:
                t = totals[group]
                extra = ', first change median %.0f ms' % statistics.median(t['first']) if t['first'] else ''
                print('%-12s %-7s %d of %d clean, %d held in all%s' % (tag, group + 's', t['clean'], t['n'], t['held'], extra))

main()
