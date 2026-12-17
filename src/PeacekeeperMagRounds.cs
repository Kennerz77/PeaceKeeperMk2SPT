using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.AssetsManager;
using EFT.InventoryLogic;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The real rounds in the Peacekeeper's magazine (user, 2026-11-16): the game's own model of each cartridge the magazine
    /// holds, at their real size, stacked inside it as a double-stack, single-feed magazine holds them (the top one
    /// centred under the feed lips, the rest staggered left and right below it), so the top ones show what's loaded
    /// when the magazine is out. On the gun's model (the clip bone) and on a loose magazine's own model. Placed from the
    /// magazine's own shape, in the clip's frame (the original's forward is its +X, up its -Z), rebuilt whenever the
    /// count or the round type changes.
    /// </summary>
    internal sealed class PeacekeeperMagRounds : MonoBehaviour
    {
        private const string ClipBone = "tag_clip";
        // The original's own top round, in each of its magazines: hidden, the real ones stand in for it
        private static readonly string[] BulletBones = { "tag_bullet", "tag_ext_mag_bullet_attach" };
        // Staggered stack, in round diameters: the first one below the top, then each further one, and side to side
        private const float FirstDrop = 0.75f, Pitch = 0.55f, Stagger = 0.45f;
        // The stack's middle this far forward of the magazine's bounds (m): on the original's own inner box (x -3.08..2.64 cm,
        // exactly a 5.56 round's 5.7 cm), whose middle is 1.4 mm ahead of the bounds' (-4.01..3.29)
        private const float StackForward = 0.0014f;

        /// <summary>Where the top round sits (the clip's frame) and which way is forward, for the chamber's feed (PeacekeeperChamber).</summary>
        internal bool TopRound(out Vector3 at, out Vector3 forward)
        {
            at = forward = Vector3.zero;
            if (Clip == null || !Measure())
                return false;
            at = Clip.TransformPoint(_top + Down * 0.7f * 0.0099f);
            forward = Clip.TransformDirection(Forward);
            return true;
        }

        /// <summary>The magazine to show (the gun's, or the loose one's).</summary>
        public System.Func<Magazine> MagazineOf;
        /// <summary>The transform the magazine's mesh hangs in: the gun's clip bone, or a loose magazine's root.</summary>
        public Transform Clip;
        private Renderer[] _bullet = new Renderer[0];
        private readonly List<GameObject> _rounds = new List<GameObject>();
        // Rounds put away, kept to be used again, never destroyed: the game notes a model's renderers when it puts the gun
        // on your back, and switching that model off later touched a destroyed round and failed, leaving no gun in the
        // hands (the Wunderwaffe's arcs did it after a melee, user 2026-11-17; these rounds are made and dropped the same way)
        private readonly Dictionary<string, List<GameObject>> _spare = new Dictionary<string, List<GameObject>>();
        private string _shown = "";
        private float _next;

        // The magazine's inside, in the clip's frame: its top (middle across and front to back) and how deep it is
        private bool _measured;
        private Vector3 _top;
        private float _depth;
        // The original's axes in the clip's frame (PeacekeeperSpace: forward +X, up -Z, left +Y)
        private static readonly Vector3 Forward = Vector3.right, Down = Vector3.forward, Across = Vector3.up;

        // One model per round type (inactive, every script off), copied for each round
        private static readonly Dictionary<string, GameObject> Templates = new Dictionary<string, GameObject>();

        /// <summary>On the gun's model: the clip bone, its original bullet hidden, the gun's magazine.</summary>
        public static void OnGun(GameObject model, PeacekeeperView view)
        {
            Transform[] all = model.GetComponentsInChildren<Transform>(true);
            Transform clip = all.FirstOrDefault(t => t.name == ClipBone);
            if (clip == null)
                return;
            PeacekeeperMagRounds rounds = model.GetComponent<PeacekeeperMagRounds>() ?? model.AddComponent<PeacekeeperMagRounds>();
            rounds.Clip = clip;
            rounds.MagazineOf = () => view.ShownWeapon()?.GetCurrentMagazine();
            rounds._bullet = all.Where(t => BulletBones.Contains(t.name)).SelectMany(t => t.GetComponentsInChildren<Renderer>(true)).ToArray();
        }

        /// <summary>On a loose magazine's own model (its root is the clip's frame).</summary>
        public static void OnLoose(GameObject model, Magazine mag)
        {
            // A magazine built as part of a gun (in the hands, on the body, in the item window) is the gun's: its rounds
            // are on the gun's clip bone (OnGun). Only a magazine on its own gets them. On the M4A1's animations the magazine
            // item in the gun shows itself (PeacekeeperM4Rig), so each has its own
            PeacekeeperMagRounds existing = model.GetComponent<PeacekeeperMagRounds>();
            // CurrentAddress, not Parent: Parent throws for an item with none (a trader's offer)
            if (!PeacekeeperM4.Ready && mag.CurrentAddress?.Container is Slot slot && slot.ParentItem is Weapon)
            {
                if (existing != null)
                {
                    existing.Clear();
                    Destroy(existing);
                }
                return;
            }
            PeacekeeperMagRounds rounds = existing ?? model.AddComponent<PeacekeeperMagRounds>();
            rounds.Clip = model.transform;
            rounds.MagazineOf = () => mag;
            rounds._shown = "";
            rounds._next = 0f;
        }

        private void Update()
        {
            if (Time.unscaledTime < _next)
                return;
            _next = Time.unscaledTime + 0.1f;
            try
            {
                Refresh();
            }
            catch (System.Exception e)
            {
                _next = Time.unscaledTime + 5f;
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper magazine rounds skipped: {e.Message}");
            }
        }

        // The magazine's own mesh. The game switches a gun on your back off in first person by the renderers it noted when it
        // put it there; the rounds, made later, stayed: a column of bullets floating behind you (seen in game, 2026-12-14)
        private Renderer _body;
        private bool _hidden;

        /// <summary>The rounds shown and hidden with the magazine they're in.</summary>
        private void FollowBody()
        {
            if (_body == null)
                _body = Clip.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.name.EndsWith("_LOD0") && r.GetComponentInParent<RoundShape>() == null);
            bool hide = _body != null && (!_body.enabled || _body.forceRenderingOff);
            if (hide == _hidden)
                return;
            _hidden = hide;
            foreach (GameObject round in _rounds)
                Hide(round, hide);
        }

        internal static void Hide(GameObject round, bool hide)
        {
            if (round == null)
                return;
            foreach (Renderer r in round.GetComponentsInChildren<Renderer>(true))
                r.forceRenderingOff = hide;
        }

        private void Refresh()
        {
            if (Clip == null || MagazineOf == null)
                return;
            FollowBody();
            foreach (Renderer r in _bullet)
                if (r != null && r.enabled)
                    r.enabled = false;
            Magazine mag = MagazineOf();
            // An M4A1 magazine shows its own rounds: none on the original's clip
            if (mag != null && !PeacekeeperIds.IsClip(mag))
                mag = null;
            // The rounds top first: the magazine's stacks in order, the last one on top
            List<Ammo> stacks = mag?.Cartridges?.Items.OfType<Ammo>().ToList() ?? new List<Ammo>();
            string key = string.Join("|", stacks.Select(a => a.TemplateId + "x" + a.StackObjectsCount));
            if (key == _shown)
                return;
            _shown = key;
            Clear();
            if (stacks.Count == 0 || !Measure())
                return;
            var order = new List<Ammo>();
            for (int s = stacks.Count - 1; s >= 0; s--)
                for (int k = 0; k < stacks[s].StackObjectsCount; k++)
                    order.Add(stacks[s]);
            for (int i = 0; i < order.Count; i++)
            {
                GameObject template = Template(order[i]);
                if (template == null)
                    break;
                float d = template.GetComponent<RoundShape>().Diameter;
                float drop = (i == 0 ? 0.7f : FirstDrop + 0.7f + Pitch * (i - 1)) * d;
                // Only as many as the magazine's length holds
                if (drop > _depth - d)
                    break;
                float side = i == 0 ? 0f : (i % 2 == 1 ? Stagger : -Stagger) * d;
                Place(template, _top + Down * drop + Across * side);
            }
        }

        /// <summary>The magazine's own meshes (not the original bullet, the rounds or a slot's item), measured once in the clip's frame.</summary>
        private bool Measure()
        {
            if (_measured)
                return true;
            Bounds mag = default;
            bool any = false;
            foreach (MeshFilter m in Clip.GetComponentsInChildren<MeshFilter>(true))
            {
                if (m.sharedMesh == null || _bullet.Any(r => r != null && r.transform == m.transform))
                    continue;
                bool skip = false;
                for (Transform t = m.transform; t != null && t != Clip; t = t.parent)
                    if ((t.name.StartsWith("mod_") && !t.name.StartsWith("mod_peacekeeper")) || t.name.StartsWith("patron_") || t.name.StartsWith("peacekeeper_mag_round"))
                        skip = true;
                if (skip)
                    continue;
                Bounds mb = ClipBounds(m);
                if (!any)
                    mag = mb;
                else
                    mag.Encapsulate(mb);
                any = true;
            }
            if (!any)
                return false;
            // Its top: the end up (-Z), in the middle of the other two, the stack a little forward of the middle so the
            // case heads stay inside the back wall low down (its back slopes forward towards the bottom)
            _top = new Vector3(mag.center.x, mag.center.y, mag.min.z) + Forward * StackForward;
            _depth = mag.size.z;
            _measured = true;
            return true;
        }

        private void Place(GameObject template, Vector3 at)
        {
            GameObject round = null;
            if (_spare.TryGetValue(template.name, out List<GameObject> spare))
                while (round == null && spare.Count > 0)
                {
                    round = spare[spare.Count - 1];
                    spare.RemoveAt(spare.Count - 1);
                }
            if (round == null)
            {
                round = Instantiate(template, Clip, false);
                round.name = "peacekeeper_mag_round";
                var kind = round.AddComponent<RoundKind>();
                kind.Template = template.name;
            }
            round.transform.SetParent(Clip, false);
            foreach (Transform t in round.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = Clip.gameObject.layer;
            var info = template.GetComponent<RoundShape>();
            // Its tip forward (towards the muzzle), real size, its middle on the spot
            Quaternion turn = Quaternion.FromToRotation(info.TipAxis, Forward);
            round.transform.localRotation = turn;
            round.transform.localScale = Vector3.one;
            round.transform.localPosition = at - turn * info.Centre;
            Hide(round, _hidden);
            round.SetActive(true);
            _rounds.Add(round);
        }

        private void Clear()
        {
            // Put away (switched off, kept for next time), never destroyed: see _spare
            foreach (GameObject g in _rounds)
                if (g != null)
                {
                    g.SetActive(false);
                    string key = g.GetComponent<RoundKind>()?.Template ?? "";
                    if (!_spare.TryGetValue(key, out List<GameObject> list))
                        _spare[key] = list = new List<GameObject>();
                    list.Add(g);
                }
            _rounds.Clear();
        }

        private void OnDisable()
        {
            Clear();
            _shown = "";
        }

        private Bounds ClipBounds(MeshFilter m)
        {
            Bounds lb = m.sharedMesh.bounds;
            var b = new Bounds(Clip.InverseTransformPoint(m.transform.TransformPoint(lb.center)), Vector3.zero);
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = lb.center + Vector3.Scale(lb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                b.Encapsulate(Clip.InverseTransformPoint(m.transform.TransformPoint(corner)));
            }
            return b;
        }

        private static int Longest(Vector3 v) => v.x >= v.y && v.x >= v.z ? 0 : v.y >= v.z ? 1 : 2;

        private static float Middle(Vector3 v)
        {
            float[] s = { v.x, v.y, v.z };
            System.Array.Sort(s);
            return s[1];
        }

        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        // ---------- The round models ----------

        /// <summary>Which round template a placed round was copied from (so a put-away one is used again for the same ammo).</summary>
        private sealed class RoundKind : MonoBehaviour
        {
            public string Template;
        }

        /// <summary>A round's shape in its own space: where its middle is, which way its tip points, how long it is.</summary>
        internal sealed class RoundShape : MonoBehaviour
        {
            public Vector3 Centre, TipAxis;
            public float Length, Diameter = 0.0099f;
        }

        /// <summary>The game's model of this round, made once per type: a still copy with every script and collider off.</summary>
        internal static GameObject Template(Ammo ammo)
        {
            string id = ammo.TemplateId.ToString();
            if (Templates.TryGetValue(id, out GameObject made) && made != null)
                return made;
            ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
            GameObject pooled = factory?.CreateItem(ammo, false);
            if (pooled == null)
                return null;
            bool wasActive = pooled.activeSelf;
            pooled.SetActive(false);
            GameObject copy = Instantiate(pooled);
            pooled.SetActive(wasActive);
            AssetPoolObject.ReturnToPool(pooled, true);
            copy.name = "peacekeeper_round_" + id;
            // No "patron_" anywhere in it: the game's magazine code reads every "patron_N" under a magazine as a round
            // number, and the round models' own parts are named "patron_9x19..." (int.Parse threw, the gun never came
            // into the hands: user, 2026-11-16 "broke my hands")
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true))
                t.name = t.name.Replace("patron_", "peacekeeperround_").Replace("Patron_", "peacekeeperround_");
            // Scripts first, then colliders and the rest (a script can require one of them)
            foreach (bool scripts in new[] { true, false })
                foreach (Component c in copy.GetComponentsInChildren<Component>(true))
                    if (c != null && !(c is Transform) && !(c is MeshFilter) && !(c is MeshRenderer) && !(c is SkinnedMeshRenderer)
                        && (c is MonoBehaviour) == scripts)
                    {
                        try
                        {
                            DestroyImmediate(c);
                        }
                        catch
                        {
                        }
                    }
            copy.transform.position = Vector3.zero;
            copy.transform.rotation = Quaternion.identity;
            copy.transform.localScale = Vector3.one;
            DontDestroyOnLoad(copy);
            var shape = copy.AddComponent<RoundShape>();
            Measure(copy, shape);
            Templates[id] = copy;
            return copy;
        }

        /// <summary>The round's long axis, which end is the tip (the narrower one) and its middle, from its meshes.</summary>
        private static void Measure(GameObject round, RoundShape shape)
        {
            var points = new List<Vector3>();
            foreach (MeshFilter m in round.GetComponentsInChildren<MeshFilter>(true))
                if (m.sharedMesh != null && m.sharedMesh.isReadable)
                    points.AddRange(m.sharedMesh.vertices.Select(v => round.transform.InverseTransformPoint(m.transform.TransformPoint(v))));
            if (points.Count == 0)
            {
                foreach (Renderer r in round.GetComponentsInChildren<Renderer>(true))
                {
                    points.Add(round.transform.InverseTransformPoint(r.bounds.min));
                    points.Add(round.transform.InverseTransformPoint(r.bounds.max));
                }
            }
            if (points.Count == 0)
            {
                shape.TipAxis = Vector3.forward;
                return;
            }
            Vector3 min = points[0], max = points[0];
            foreach (Vector3 p in points)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            Vector3 size = max - min;
            int axis = Longest(size);
            shape.Centre = (min + max) * 0.5f;
            shape.Length = size[axis];
            shape.Diameter = Mathf.Max(0.002f, Middle(size));
            Vector3 dir = Axis(axis);
            // The tip end is the narrower: the widest point within the end tenth at each end
            float lo = min[axis], hi = max[axis], band = (hi - lo) * 0.1f;
            float wideLo = 0f, wideHi = 0f;
            foreach (Vector3 p in points)
            {
                Vector3 off = p - shape.Centre;
                off[axis] = 0f;
                float r = off.magnitude;
                if (p[axis] < lo + band)
                    wideLo = Mathf.Max(wideLo, r);
                else if (p[axis] > hi - band)
                    wideHi = Mathf.Max(wideHi, r);
            }
            shape.TipAxis = wideHi <= wideLo ? dir : -dir;
        }
    }
}
