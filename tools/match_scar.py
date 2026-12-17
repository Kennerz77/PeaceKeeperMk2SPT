"""The original's Peacekeeper fire shaped to sit like the game's SCAR-L's (user, 2026-12-14: "i like the shooting sounds
we have on it but can we make the bo3 shooting sounds sound like the current one"), into sounds\\pk_<env>[_tail].wav.

    C:\\Git\\.venv\\Scripts\\python.exe -I tools\\match_scar.py

The SCAR's clips are only measured (tone, how each shot swells and fades, how the echo dies away); none of their audio goes
into the result. For each of its close banks (outdoor, indoor, and both suppressed):
  * body: the original's automatic loop with its low layer and action layer, as 16 shots the length of the SCAR's loop (the
    game loops body clips of one gun in step), its tone moved to the SCAR's in third-octaves, its shots' envelope most of
    the way to the SCAR's;
  * tail: the original's stop, its tone moved the same way, over an echo made of noise that dies away as the SCAR's does.
"""
import io
import os
import sys
import wave

import numpy as np
import UnityPy

GAME = r'D:\OTHER LAUNCHERS\BUTTERSTATE\EscapeFromTarkov_Data\StreamingAssets\Windows\assets\content\audio\banks'
PK = r'E:\GrayWolf\Peacekeeper\bo3\sounds\all\wpn\assault\peace_keeper'
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sounds')
SR = 44100
SHOTS = 16
rng = np.random.default_rng(115)


def wav(data):
    with wave.open(data) as w:
        a = np.frombuffer(w.readframes(w.getnframes()), np.int16).reshape(-1, w.getnchannels()).astype(np.float64) / 32768
        return a.mean(1), w.getframerate()


def resample(a, n):
    """To n samples, by its spectrum (no aliasing)."""
    f = np.fft.rfft(a)
    out = np.zeros(n // 2 + 1, complex)
    k = min(len(f), len(out))
    out[:k] = f[:k]
    return np.fft.irfft(out, n) * n / len(a)


def pk(*path):
    a, sr = wav(os.path.join(PK, *path))
    return resample(a, int(round(len(a) * SR / sr)))


def bands():
    c = 1000 * 2.0 ** (np.arange(-16, 13) / 3)
    return c[(c > 30) & (c < 17000)]


def band_levels(a):
    p = np.abs(np.fft.rfft(a)) ** 2 / len(a)
    f = np.fft.rfftfreq(len(a), 1 / SR)
    return np.array([p[(f >= c * 2 ** (-1 / 6)) & (f < c * 2 ** (1 / 6))].sum() / len(a) + 1e-14 for c in bands()])


def retone(a, target, limit=15.0, loop=False):
    """a with its third-octave levels moved to target's, minimum phase so nothing is heard before a shot."""
    gain = np.clip(10 * np.log10(band_levels(target) / band_levels(a)), -60, 60)
    gain -= np.median(gain)
    gain = np.clip(gain, -limit, limit)
    n = len(a) if loop else len(a) + 8192
    f = np.fft.rfftfreq(n, 1 / SR)
    db = np.interp(np.log2(np.maximum(f, 1)), np.log2(bands()), gain)
    full = np.concatenate([db, db[-2:0:-1] if n % 2 == 0 else db[:0:-1]]) * np.log(10) / 20
    cep = np.fft.ifft(full).real
    fold = np.zeros(n)
    fold[0] = cep[0]
    half = n // 2
    fold[1:half] = 2 * cep[1:half]
    fold[half] = cep[half]
    h = np.exp(np.fft.rfft(fold))
    out = np.fft.irfft(np.fft.rfft(a, n) * h, n)
    return out[:len(a)]


def smooth(x, ms, loop=False):
    n = max(1, int(ms * SR / 1000)) | 1
    k = np.hanning(n + 2)[1:-1]
    k /= k.sum()
    return np.convolve(np.concatenate([x[-n:], x, x[:n]]) if loop else np.pad(x, n, 'edge'), k, 'same')[n:-n]


def shot_envelope(loop):
    """One shot's swell and fade, averaged over the loop's, starting at its onset."""
    env = np.sqrt(smooth(loop ** 2, 2.5, True))
    per = len(loop) / SHOTS
    grid = np.arange(1000) / 1000 * per
    one = np.mean([np.interp((s * per + grid) % len(loop), np.arange(len(loop)), env) for s in range(SHOTS)], 0)
    return one


def onset(one):
    d = np.diff(np.log(np.concatenate([one[-60:], one]) + 1e-5), 20)
    return int((np.argmax(np.convolve(d, np.ones(20), 'same')) - 40) % 1000) if len(d) else 0


def body(layers, target):
    """The original's loop as SHOTS shots, the length of target, its first shot where target's is."""
    main = layers[0]
    count = int(round(len(main) / SR / 0.092))
    mixed = np.zeros(len(main))
    for a, level in zip(layers, (1.0, 0.45, 0.6)):
        a = np.tile(a, int(np.ceil(len(main) / len(a))))[:len(main)] if len(a) < len(main) else a[:len(main)]
        mixed += a / (np.sqrt((a ** 2).mean()) + 1e-9) * np.sqrt((main ** 2).mean()) * level
    per = len(main) / count
    long = np.tile(mixed, int(np.ceil(SHOTS / count)))[:int(round(per * SHOTS))]
    long = resample(long, len(target))
    long = retone(long, target, loop=True)
    mine, theirs = shot_envelope(long), shot_envelope(target)
    move = int(round((onset(theirs) - onset(mine)) / 1000 * len(target) / SHOTS))
    long = np.roll(long, move)
    mine = shot_envelope(long)
    ratio = (theirs / theirs.mean() + 0.02) / (mine / mine.mean() + 0.02)
    ratio = np.clip(ratio, 0.2, 4.0) ** 0.75
    per = len(target) / SHOTS
    gain = np.interp((np.arange(len(target)) % per) / per * 1000, np.arange(1001), np.append(ratio, ratio[0]))
    long = long * smooth(gain, 1.5, True)
    long = retone(long, target, limit=9, loop=True)
    return long


def echo(target, channels):
    """Noise that dies away in every band as target does."""
    n = len(target)
    f = np.fft.rfftfreq(n, 1 / SR)
    spec = np.fft.rfft(target)
    noise = [np.fft.rfft(rng.standard_normal(n)) for _ in range(channels)]
    out = np.zeros((n, channels))
    for c in bands()[::1]:
        m = np.exp(-0.5 * (np.log2(np.maximum(f, 1) / c) / (1 / 6)) ** 2)
        env = np.sqrt(smooth(np.fft.irfft(spec * m, n) ** 2, 45))
        for ch in range(channels):
            b = np.fft.irfft(noise[ch] * m, n)
            out[:, ch] += b / (np.sqrt(smooth(b ** 2, 45)) + 1e-9) * env
    return out


def settle(a, target):
    """a, held in every third-octave band to how fast target dies away: the original's stop rings on at the bottom for half a
    second, which came out as a boom after every single shot and burst (user, 2026-12-14). Nothing is ever turned up. The
    bottom, under 150 Hz, goes a little further down once the crack is over."""
    size, pad = len(a), 4096  # the filters ring both ways: room at the ends, or the start would come round to the end
    a, target = np.pad(a, pad), np.pad(target, pad)
    n = len(a)
    f = np.fft.rfftfreq(n, 1 / SR)
    out = np.zeros(n)
    spec, theirs = np.fft.rfft(a), np.fft.rfft(target)
    weights = [np.exp(-0.5 * (np.log2(np.maximum(f, 1) / c) / (1 / 6)) ** 2) for c in bands()]
    total = np.maximum(sum(weights), 1e-6)
    t = (np.arange(n) - pad) / SR
    for c, w in zip(bands(), weights):
        mine = np.fft.irfft(spec * w / total, n)
        env = lambda x: np.sqrt(smooth(x ** 2, 30)) + 1e-9
        gain = np.minimum(1.0, env(np.fft.irfft(theirs * w / total, n)) * 1.1 / env(mine))
        if c < 150:
            gain = gain * 10 ** (-5 * np.clip((t - 0.05) / 0.1, 0, 1) / 20)
        out += mine * gain
    return out[pad:pad + size]


def lighter(a, loop=False):
    """3 dB off the bottom (under about 110 Hz): the loop has the original's low layer in it as well."""
    n = len(a)
    f = np.fft.rfftfreq(n, 1 / SR)
    return np.fft.irfft(np.fft.rfft(a) * 10 ** (-3 / (1 + (f / 110) ** 4) / 20), n)


def loud(a):
    return np.sqrt((a ** 2).mean())


def limited(a, level, ceiling=0.97, loop=False):
    """a brought to this loudness with its peaks held under the ceiling: turned down for a millisecond or two round each
    peak, not clipped. A few passes, as each takes a little loudness off."""
    a = a * (level / loud(a))
    ahead = int(0.0015 * SR)
    for _ in range(12):
        top = np.abs(a).max(1)
        pad = np.concatenate([top[-ahead:], top, top[:ahead]]) if loop else np.pad(top, ahead)
        hold = np.lib.stride_tricks.sliding_window_view(pad, 2 * ahead + 1).max(1)
        gain = np.minimum(1.0, ceiling / np.maximum(hold, 1e-9))
        gain = np.minimum(smooth(gain, 2.0, loop), ceiling / np.maximum(top, 1e-9))
        a = a * np.minimum(gain, 1.0)[:, None]
        if loud(a) > level * 0.985:
            break
        a = a * min(level / loud(a), 1.25)
    return np.clip(a, -ceiling, ceiling)


def save(name, a):
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(a.shape[1])
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((np.clip(a, -1, 1) * 32767).astype(np.int16).tobytes())


def off(a, b):
    """How far apart two sounds' tones are: the typical third-octave difference, dB, level aside."""
    d = 10 * np.log10(band_levels(a) / band_levels(b))
    return np.abs(d - np.median(d)).mean()


def main():
    clips = {}
    for bank in ('m4a1.bundle', 'rsass.bundle'):
        for o in UnityPy.load(os.path.join(GAME, bank)).objects:
            if o.type.name == 'AudioClip' and o.peek_name().startswith('scar_l_'):
                c = o.read()
                a, sr = wav(io.BytesIO(next(iter(c.samples.values()))))
                clips[c.m_Name] = resample(a, int(round(len(a) * SR / sr)))
    plain = [pk('plr', 'shot', 'wpn_ar_pk_loop.wav'), pk('plr', 'shot', 'wpn_ar_pk_loop_act.wav'), pk('lfe', 'wpn_ar_pk_loop_lfe.wav')]
    quiet = [pk('suppressed', 'plr', 'shot', 'wpn_ar_pk_suppressed_loop.wav'), pk('suppressed', 'plr', 'shot', 'wpn_ar_pk_suppressed_loop_act.wav')]
    stop, quiet_stop = pk('plr', 'shot', 'wpn_ar_pk_stop.wav'), pk('suppressed', 'plr', 'shot', 'wpn_ar_pk_suppressed_stop.wav')
    for env in ('outdoor_close', 'indoor_close', 'outdoor_silenced_close', 'indoor_silenced_close'):
        silenced = 'silenced' in env
        target, tail = clips['scar_l_' + env], clips['scar_l_' + env + '_tail']
        b = body(quiet if silenced else plain, target)
        for _ in range(3):  # holding the peaks down shifts the tone a little: both, until they agree
            b = limited(b[:, None], loud(target), loop=True)[:, 0]
            b = retone(b, target, limit=6, loop=True)
        b = limited(lighter(b)[:, None], loud(target) * 0.94, loop=True)[:, 0]
        save('pk_' + env, b[:, None])
        mine = quiet_stop if silenced else stop
        mine = np.pad(mine, (0, max(0, len(tail) - len(mine))))[:len(tail)]
        mine = retone(mine, tail)
        head = int(0.12 * SR)
        mine *= loud(tail[:head]) / (loud(mine[:head]) + 1e-9)
        t = mine[:, None] * 0.75 + echo(tail, 2) * 0.7
        # The head keeps the SCAR's loudness, the rest falls where it falls
        for ch in range(2):
            t[:, ch] = settle(t[:, ch], tail)
        t = limited(t, loud(t) * loud(tail[:head]) / loud(t[:head].mean(1)))
        t[-int(0.05 * SR):] *= np.linspace(1, 0, int(0.05 * SR))[:, None]
        save('pk_' + env + '_tail', t)
        raw = (quiet if silenced else plain)[0]
        print(f'{env}: body {len(b) / SR:.3f} s, tone {off(raw, target):.1f} dB off before, {off(b, target):.1f} after; tail {len(t) / SR:.2f} s, '
              f'{off(stop if not silenced else quiet_stop, tail):.1f} before, {off(t[:, 0], tail):.1f} after; level {20 * np.log10(loud(b)):.1f} dB of {20 * np.log10(loud(target)):.1f}, peak {np.abs(b).max():.2f}, shot envelope match {np.corrcoef(shot_envelope(b), shot_envelope(target))[0, 1]:.2f}')


if __name__ == '__main__':
    sys.exit(main())
