"""Prepares the original's Peacekeeper sounds (GrayWolf export) for the Unity import, into sounds_source\\.

    C:\\Git\\.venv\\Scripts\\python.exe -I tools\\prepare_sounds.py

The original's automatic fire is three stems: start (the first shot), loop (shots 0.092 s apart: 652 a
minute) and stop (the tail after the last shot). EFT plays an automatic gun the same way: the body sound looped while
the trigger is held, then the tail. So:
  * peacekeeper_loop: the player loop with its low-end loop (lfe) mixed under it
  * peacekeeper_tail: the stop
  * peacekeeper_pap_loop: the Pack-a-Punched loop (Pack-a-Punch plays it on the upgraded gun)
plus the reload foley. All mono (EFT plays them as 3D sounds) and brought up to a level with the other guns.
"""
import os
import wave

import numpy as np

# The Peacekeeper MK2's own export (GrayWolf disk-export of zm_levelcommon, 2026-12-13) and the shared BO3 export (the
# Pack-a-Punch layer)
ROOT = r'E:\GrayWolf\Peacekeeper\bo3'
SHARED = os.environ.get('KZ_GRAYWOLF_BO3', r'E:\GrayWolf\exported_files\bo3')
WPN = os.path.join(ROOT, 'sounds', 'all', 'wpn', 'assault', 'peace_keeper')
FLY = os.path.join(ROOT, 'sounds', 'all', 'fly', 'weapon', 'reload', 'assault', 'peacekeeper')
PAP_LAST = os.path.join(SHARED, 'sounds', 'all', 'wpn', 'pap', 'systemized', 'plr', 'wpn_pap_last.wav')
# 652 rounds a minute: a shot every 0.092 s
SHOT = 0.092
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'sounds_source')


def read(path):
    with wave.open(path) as w:
        sr, ch, n = w.getframerate(), w.getnchannels(), w.getnframes()
        a = np.frombuffer(w.readframes(n), dtype=np.int16).reshape(-1, ch).astype(np.float32) / 32768
    return a, sr


def write(path, a, sr):
    a = np.clip(a, -1, 1)
    with wave.open(path, 'wb') as w:
        w.setnchannels(a.shape[1])
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes((a * 32767).astype(np.int16).tobytes())


def louder(a, target_rms_db):
    """Mono, raised to the target loudness, with a soft limiter keeping the peaks under full scale."""
    if a.shape[1] > 1:
        a = a.mean(axis=1, keepdims=True)
    rms = np.sqrt((a ** 2).mean()) + 1e-9
    b = a * (10 ** (target_rms_db / 20) / rms)
    knee = 0.7
    over = np.abs(b) > knee
    b[over] = np.sign(b[over]) * (knee + (1 - knee) * np.tanh((np.abs(b[over]) - knee) / (1 - knee)))
    return b * 0.98


def mix(a, b, gain):
    a = a.mean(axis=1, keepdims=True)
    b = b.mean(axis=1, keepdims=True) * gain
    n = max(len(a), len(b))
    out = np.zeros((n, 1), np.float32)
    out[:len(a)] += a
    out[:len(b)] += b
    return out


def one_shot(a, sr, length=0.112, fade=0.015):
    """The loop's first shot: up to just before the next one starts, with a short fade so it doesn't click."""
    a = a[:int(length * sr)].copy()
    n = int(fade * sr)
    a[-n:] *= np.linspace(1, 0, n)[:, None]
    return a


def with_finish(shot, stop, sr, level=0.9):
    """The shot with the original's finish (its stop tail) laid over it from the start."""
    shot = shot.mean(axis=1, keepdims=True) if shot.shape[1] > 1 else shot
    stop = stop.mean(axis=1, keepdims=True) if stop.shape[1] > 1 else stop
    n = max(len(shot), len(stop))
    out = np.zeros((n, 1), np.float32)
    out[:len(shot)] += shot
    out[:len(stop)] += stop * level
    return out


def punchy(a, sr, attack_rms_db=-5.0):
    """Raised so the first 0.12 s (the bang) sits at this loudness, soft-limited under full scale."""
    head = a[:int(0.12 * sr)]
    rms = np.sqrt((head ** 2).mean()) + 1e-9
    b = a * (10 ** (attack_rms_db / 20) / rms)
    knee = 0.6
    over = np.abs(b) > knee
    b[over] = np.sign(b[over]) * (knee + (1 - knee) * np.tanh((np.abs(b[over]) - knee) / (1 - knee)))
    return b * 0.98


def main():
    os.makedirs(OUT, exist_ok=True)
    loop, sr = read(os.path.join(WPN, 'plr', 'shot', 'wpn_ar_pk_loop.wav'))
    lfe, _ = read(os.path.join(WPN, 'lfe', 'wpn_ar_pk_loop_lfe.wav'))
    # The lfe loop can run longer than the shot loop: only the loop's own length, so it still loops seamlessly
    write(os.path.join(OUT, 'peacekeeper_loop.wav'), louder(mix(loop, lfe[:len(loop)], 0.5), -11), sr)
    stop, sr = read(os.path.join(WPN, 'plr', 'shot', 'wpn_ar_pk_stop.wav'))
    write(os.path.join(OUT, 'peacekeeper_tail.wav'), louder(stop, -20), sr)
    # One whole shot per round (each cut short by the next one in game, so only a burst's last rings out): the loop's
    # first shot plus the stop sound's ring-out, raised to be heard
    lfe_n = lfe[:len(loop)]
    head = one_shot(mix(loop, lfe_n, 0.5), sr, length=SHOT, fade=0.012)
    tail = stop.mean(axis=1, keepdims=True)[int(0.05 * sr):].copy()
    fin = int(0.03 * sr)
    tail[:fin] *= np.linspace(0, 1, fin)[:, None]

    def with_tail(bang):
        at = int(0.07 * sr)
        out = np.zeros((max(len(bang), at + len(tail)), 1), np.float32)
        out[:len(bang)] += bang
        out[at:at + len(tail)] += tail * 1.5
        return out

    write(os.path.join(OUT, 'peacekeeper_shot.wav'), punchy(with_tail(head), sr, -2.0), sr)
    # Pack-a-Punched (Writ of Shamash): the plain shot with the BO3 Pack-a-Punch tail ringing out after it
    shot = with_tail(head)
    if os.path.exists(PAP_LAST):
        pap_last, _ = read(PAP_LAST)
        pap_last = pap_last.mean(axis=1, keepdims=True)
        at = int(0.03 * sr)
        out = np.zeros((max(len(shot), at + len(pap_last)), 1), np.float32)
        out[:len(shot)] += shot
        out[at:at + len(pap_last)] += pap_last * 0.3
        shot = out
    write(os.path.join(OUT, 'peacekeeper_pap_shot.wav'), punchy(shot, sr, -2.0), sr)
    # The reload foley, named after the original's sound notes (fly_pk_bolt_release plays fly_pk_bolt_forward.wav)
    for name, file in (('fly_pk_bolt_back', 'fly_pk_bolt_back'), ('fly_pk_bolt_release', 'fly_pk_bolt_forward'),
                       ('fly_pk_mag_out', 'fly_pk_mag_out'), ('fly_pk_mag_in', 'fly_pk_mag_in')):
        a, sr = read(os.path.join(FLY, file + '.wav'))
        write(os.path.join(OUT, name + '.wav'), louder(a, -14), sr)
    print('sounds_source:', ', '.join(sorted(os.listdir(OUT))))


if __name__ == '__main__':
    main()
