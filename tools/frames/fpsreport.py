"""Counts held frames in framegaps.py recordings: python fpsreport.py <folder> <tag> [tag ...]

For each fps-<tag>-<kind>.csv in the folder (kind: slide, open1-3, close1-3), takes the motion (the
longest run of updates covering 20,000 pixels or more, ending at a pause of 80 ms) and reports how
many updates it had, how long it lasted, the median gap, and the held frames: gaps over 12.5 ms on
this 120 Hz screen where the recorder didn't fold updates together itself. With --where, also when
in the motion each held frame fell.
"""
import csv, os, statistics, sys

def motion(path):
    rows = [(float(r['present_ms']), int(r['frames']), int(r['area'])) for r in csv.DictReader(open(path))]
    big = [r for r in rows[1:] if r[2] >= 20000 or r[2] < 0]
    if len(big) < 3: return None
    runs = [[big[0]]]
    for r in big[1:]:
        if r[0] - runs[-1][-1][0] > 80: runs.append([r])
        else: runs[-1].append(r)
    return max(runs, key=len)

def main():
    args = [a for a in sys.argv[1:] if a != '--where']
    where = '--where' in sys.argv
    folder, tags = args[0], args[1:]
    for tag in tags:
        for kind in ['slide', 'open1', 'open2', 'open3', 'close1', 'close2', 'close3']:
            p = os.path.join(folder, 'fps-%s-%s.csv' % (tag, kind))
            if not os.path.exists(p): continue
            run = motion(p)
            if not run: print('%-12s %-7s too few updates' % (tag, kind)); continue
            gaps = [b[0] - a[0] for a, b in zip(run, run[1:])]
            missed = sum(1 for r in run[1:] if r[1] > 1)
            held = [(round(b[0] - a[0], 1), round(b[0] - run[0][0])) for a, b in zip(run, run[1:]) if b[0] - a[0] > 12.5 and b[1] == 1]
            line = '%-12s %-7s %3d updates in %4.0f ms, median %4.1f ms, held %2d %s' % (
                tag, kind, len(run), run[-1][0] - run[0][0], statistics.median(gaps) if gaps else 0, len(held), [h[0] for h in held][:12])
            if missed: line += ', tool missed %d' % missed
            if where and held: line += ', at ' + ' '.join('%d' % h[1] for h in held) + ' ms'
            print(line)

main()
