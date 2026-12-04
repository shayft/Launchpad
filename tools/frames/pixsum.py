"""One line per framepix.py recording: python pixsum.py <folder> <tag> [tag ...]

Reads pix-<tag>-<kind>.npz (and the matching .txt with the time the action started, QPC ms) and
reports, for a strip at the left of the screen (page icons and wallpaper, away from a folder's
panel): when it started and stopped changing, its brightness before and after, how far it dipped
below or rose above both (a flicker), its sharpness before and after, when it was half way to
blurred, frames the recorder folded together, and held frames (gaps over 12.5 ms it didn't fold).
"""
import glob, os, sys
import numpy as np

def main():
    folder = sys.argv[1]
    for tag in sys.argv[2:]:
        for path in sorted(glob.glob(os.path.join(folder, 'pix-%s-*.npz' % tag))):
            kind = path.rsplit('-', 1)[1][:-4]
            z = np.load(path); t, folded, pics = z['t'], z['frames'], z['pics']
            at = float(open(path[:-4] + '.txt').read())
            h, w = pics.shape[1:3]
            s = pics[:, int(h * .12):int(h * .88), int(w * .01):int(w * .14), :3].astype(np.float32)
            lum = s[..., 2] * .2126 + s[..., 1] * .7152 + s[..., 0] * .0722
            mean = lum.mean(axis=(1, 2)); edges = np.abs(np.diff(lum, axis=2)).mean(axis=(1, 2))
            rel = t - at
            moving = np.where(np.abs(np.diff(mean)) > 0.05)[0]
            if not len(moving):
                print('%-6s %-10s no change' % (tag, kind)); continue
            first, last = moving[0] + 1, moving[-1] + 1
            start, end = mean[first - 1], mean[last]
            lo, hi = min(start, end), max(start, end)
            under = max(0, lo - mean[first:last + 1].min()); over = max(0, mean[first:last + 1].max() - hi)
            blur = np.where(edges < (edges[first - 1] + edges[last]) / 2)[0]
            later = blur[blur >= first - 1]
            half = ', half-blurred at %.0f ms' % rel[later[0]] if edges[last] < edges[first - 1] and len(later) else ''
            fold = int(sum(f - 1 for f in folded[first:last + 1] if f > 1))
            gaps = np.diff(t[first:last + 1])
            held = [round(float(g), 1) for g, f in zip(gaps, folded[first + 1:last + 1]) if g > 12.5 and f == 1]
            print('%-6s %-10s change %4.0f-%4.0f ms, brightness %5.2f -> %5.2f, dip below %4.2f, above %4.2f, edges %4.2f -> %4.2f%s, folded %d, held %s' % (
                tag, kind, rel[first], rel[last], start, end, under, over, edges[first - 1], edges[last], half, fold, held))

main()
