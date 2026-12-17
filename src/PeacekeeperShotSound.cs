using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The Peacekeeper's fire, played from our own audio sources: the original's single shot per round (the Pack-a-Punched
    /// one on an upgraded gun), each cut short by the next, so only the last round of a burst rings out. EFT's weapon sound player
    /// ran the shots through its own gunshot mix, which came out quiet and muffled (user, 2026-11-15), so the gun's
    /// own shot bank is silent. Yours plays in your head, others' where they stand. Since 2026-12-14 only for a
    /// Pack-a-Punched gun, or until the SCAR's sounds have loaded: a plain gun fires with those (PeacekeeperScarSound).
    /// </summary>
    internal class PeacekeeperShotSound : MonoBehaviour
    {
        private const int Voices = 16;
        // No shot for this long after the last: the burst is over and the tail plays
        private const float TailAfter = 0.16f;

        private static AudioClip _shot, _pap, _tail;
        private static readonly List<AudioSource> Pool = new List<AudioSource>();
        private static int _next;

        // Each gun's last shot still ringing: a new shot fades it out, so only the burst's last shot rings out to the
        // end (every round ringing out stacked into an echo of shots after a burst: user, 2026-11-16)
        private static readonly Dictionary<string, AudioSource> Ringing = new Dictionary<string, AudioSource>();
        private static readonly List<(AudioSource source, float from, float volume)> Fading = new List<(AudioSource, float, float)>();
        private const float FadeTime = 0.07f;

        // Guns firing now: when they last fired, and where
        private static readonly Dictionary<string, (float at, Vector3 where, bool mine)> Firing = new Dictionary<string, (float, Vector3, bool)>();

        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(BallisticsCalculator), nameof(BallisticsCalculator.CreateShot)),
                postfix: new HarmonyMethod(typeof(PeacekeeperShotSound).GetMethod(nameof(CreateShotPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
        }

        /// <summary>The clips ride in the gun's bundle, on its sound player (the view hands it over as a model appears).</summary>
        public static void Load(WeaponSoundPlayer sounds)
        {
            if (_shot != null || sounds?.AdditionalSounds == null)
                return;
            AudioClip Clip(string ev) => sounds.AdditionalSounds.FirstOrDefault(e => e?.EventName == ev)?.SoundClips?.FirstOrDefault();
            _shot = Clip("SndPeacekeeperShot");
            _pap = Clip("SndPeacekeeperPapShot");
            _tail = Clip("SndPeacekeeperTail");
            if (_shot == null)
                PeacekeeperPlugin.Log.LogWarning("Peacekeeper shot sound missing from the gun's bundle");
        }

        private static void CreateShotPostfix(Shot __result, Item weapon, int fragmentIndex)
        {
            try
            {
                if (__result == null || fragmentIndex != 0 || !PeacekeeperIds.Is(weapon))
                    return;
                Vector3 at = __result.CurrentPosition;
                Camera cam = Camera.main;
                bool mine = cam != null && Vector3.Distance(cam.transform.position, at) < 2.5f;
                bool upgraded = PeacekeeperPaP.IsInfused(weapon);
                // A plain gun fires through the game's own sound player with the SCAR's sounds (PeacekeeperScarSound)
                if (!upgraded && PeacekeeperScarSound.Ready)
                    return;
                if (Ringing.TryGetValue(weapon.Id, out AudioSource before) && before != null && before.isPlaying)
                    Fading.Add((before, Time.time, before.volume));
                // Through the Dampensator: our own shot, quieter and muffled (the original's suppressed shot wasn't exported)
                bool silenced = weapon is Weapon gun && PeacekeeperParts.Fitted(gun, "silencer");
                Ringing[weapon.Id] = Play(upgraded && _pap != null ? _pap : _shot, at, mine, silenced ? SilencedLevel : 1f, silenced);
                Firing[weapon.Id] = (Time.time, at, mine);
            }
            catch (System.Exception e)
            {
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper shot sound skipped: {e.Message}");
            }
        }

        private void Update()
        {
            for (int i = Fading.Count - 1; i >= 0; i--)
            {
                var (source, from, volume) = Fading[i];
                float k = (Time.time - from) / FadeTime;
                if (source == null || k >= 1f)
                {
                    if (source != null)
                        source.Stop();
                    Fading.RemoveAt(i);
                    continue;
                }
                source.volume = volume * (1f - k);
            }
            if (Firing.Count == 0)
                return;
            foreach (string id in Firing.Keys.ToList())
            {
                var (at, where, mine) = Firing[id];
                if (Time.time - at < TailAfter)
                    continue;
                Firing.Remove(id);
                // Each shot carries the original's finish already (every round rings out): nothing more at the end
            }
        }

        private const float SilencedLevel = 0.45f, SilencedCutoff = 1800f;

        private static AudioSource Play(AudioClip clip, Vector3 at, bool mine, float level, bool silenced = false)
        {
            if (clip == null)
                return null;
            AudioSource s = Voice();
            AudioLowPassFilter filter = s.GetComponent<AudioLowPassFilter>();
            if (filter != null)
                filter.enabled = silenced;
            else if (silenced)
                s.gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = SilencedCutoff;
            s.transform.position = at;
            s.spatialBlend = mine ? 0f : 1f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 4f;
            s.maxDistance = 150f;
            s.volume = PeacekeeperSettings.ShotVolume.Value * level;
            s.pitch = Random.Range(0.98f, 1.02f);
            s.clip = clip;
            s.Play();
            return s;
        }

        private static AudioSource Voice()
        {
            Pool.RemoveAll(p => p == null);
            if (Pool.Count < Voices)
            {
                var go = new GameObject("Peacekeeper_ShotVoice");
                DontDestroyOnLoad(go);
                AudioSource src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                Pool.Add(src);
                return src;
            }
            // The oldest voice that isn't fading out (a fading one would be stopped under the new shot)
            for (int tries = 0; tries < Pool.Count; tries++)
            {
                AudioSource candidate = Pool[_next++ % Pool.Count];
                if (!Fading.Any(f => f.source == candidate))
                    return candidate;
            }
            return Pool[_next++ % Pool.Count];
        }
    }
}
