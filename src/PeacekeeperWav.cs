using System;
using System.IO;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>Loads the mod's own WAV sounds (the shot sounds) into clips.</summary>
    internal static class PeacekeeperWav
    {
        /// <summary>A plain 16-bit PCM WAV (Greyhound's export) into a clip.</summary>
        internal static AudioClip Load(string path)
        {
            if (!File.Exists(path))
            {
                PeacekeeperPlugin.Log.LogWarning($"Sound missing: {path}");
                return null;
            }
            byte[] bytes = File.ReadAllBytes(path);
            int channels = BitConverter.ToInt16(bytes, 22), rate = BitConverter.ToInt32(bytes, 24);
            // Walk the chunks to "data" (there can be others before it)
            int at = 12;
            while (at + 8 <= bytes.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(bytes, at, 4);
                int size = BitConverter.ToInt32(bytes, at + 4);
                if (id == "data")
                {
                    int count = Math.Min(size, bytes.Length - at - 8) / 2;
                    var samples = new float[count];
                    for (int i = 0; i < count; i++)
                        samples[i] = BitConverter.ToInt16(bytes, at + 8 + i * 2) / 32768f;
                    AudioClip clip = AudioClip.Create("peacekeeper_" + Path.GetFileNameWithoutExtension(path), count / channels, channels, rate, false);
                    clip.SetData(samples, 0);
                    return clip;
                }
                at += 8 + size + (size & 1);
            }
            return null;
        }
    }
}
