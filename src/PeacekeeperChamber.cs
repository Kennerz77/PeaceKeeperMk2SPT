using System.Collections.Generic;
using System.Linq;
using EFT.InventoryLogic;
using UnityEngine;

namespace Peacekeeper
{
    /// <summary>
    /// The round really in the Peacekeeper's chamber (user, 2026-12-13: "dynamic bullet in the chamber and mag and feeding
    /// system and ejection"), seen through the ejection port the importer cut (PeacekeeperImporter.BuildPort): the game's
    /// own model of the chambered cartridge, at real size, its head against the bolt face at the peacekeeper_chamber marker,
    /// its tip towards the muzzle. Nothing when the chamber is empty or holds a spent case (the case is thrown from the
    /// port by the game's own ejection, shellport at tag_brass).
    /// Feeding: when a round comes into an empty chamber (the reload's bolt release, a racked round), it slides up from the
    /// magazine's top (PeacekeeperMagRounds.TopRound) into the chamber, the way the bolt strips it, instead of appearing.
    /// Between shots in automatic fire the chamber is empty only for a frame or two: those rounds just appear.
    /// Cheap: a few field reads a frame, the round model made once per ammo type and kept.
    /// The chamber check and the inspect light the receiver's inside a little (user, 2026-12-14: "when inspecting the chamber
    /// - i cant see into the gun its black"): one small point light, no shadows, only while those play.
    /// </summary>
    internal sealed class PeacekeeperChamber : MonoBehaviour
    {
        private const string ChamberName = "peacekeeper_chamber";
        private const float FeedTime = 0.11f;
        // Empty at least this long before a round comes in: a feed worth showing (a reload), not the next shot's round
        private const float FeedAfterEmpty = 0.2f;

        public System.Func<Weapon> WeaponOf;
        private Transform _chamber, _tip, _up, _lightAt;
        private Animator _hands;
        private Light _light;
        private static readonly int CheckHash = Animator.StringToHash("CHECK CHAMBER"), CheckCaughtHash = Animator.StringToHash("CHECK CHAMBER CATCHED"),
            LookHash = Animator.StringToHash("LOOK");
        private const float LightIntensity = 1.4f, LightRange = 0.07f, LightFade = 6f;
        private PeacekeeperMagRounds _mag;
        private GameObject _round;
        private string _shown = "";
        private float _emptySince = -1f, _feedStart = -1f, _retryAt;
        private Vector3 _feedFrom, _feedFromForward;
        // Round models put away, never destroyed (see PeacekeeperMagRounds._spare)
        private readonly Dictionary<string, GameObject> _spare = new Dictionary<string, GameObject>();

        /// <summary>On the gun's model, beside its magazine rounds (call after PeacekeeperMagRounds.OnGun).</summary>
        public static void OnGun(GameObject model, PeacekeeperView view)
        {
            Transform[] all = model.GetComponentsInChildren<Transform>(true);
            Transform chamber = all.FirstOrDefault(t => t.name == ChamberName);
            if (chamber == null)
                return; // a bundle from before the port
            PeacekeeperChamber c = model.GetComponent<PeacekeeperChamber>() ?? model.AddComponent<PeacekeeperChamber>();
            c._chamber = chamber;
            c._tip = all.FirstOrDefault(t => t.name == ChamberName + "_tip");
            c._up = all.FirstOrDefault(t => t.name == ChamberName + "_up");
            c._mag = model.GetComponent<PeacekeeperMagRounds>();
            c._lightAt = all.FirstOrDefault(t => t.name == "peacekeeper_port_light");
            c._hands = model.GetComponentInChildren<Animator>(true);
            c.WeaponOf = view.ShownWeapon;
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < _retryAt || _chamber == null || _tip == null)
                return;
            try
            {
                Tick();
            }
            catch (System.Exception e)
            {
                _retryAt = Time.unscaledTime + 5f;
                PeacekeeperPlugin.Log.LogWarning($"Peacekeeper chamber round skipped: {e.Message}");
            }
        }

        private void Tick()
        {
            Weapon gun = WeaponOf?.Invoke();
            Ammo ammo = null;
            if (gun?.Chambers != null && gun.Chambers.Length > 0)
                ammo = gun.Chambers[0].ContainedItem as Ammo;
            if (ammo != null && ammo.IsUsed)
                ammo = null;
            string key = ammo != null ? ammo.TemplateId.ToString() : "";
            if (key != _shown)
            {
                bool feed = key != "" && _shown == "" && _emptySince >= 0f && Time.time - _emptySince >= FeedAfterEmpty;
                _shown = key;
                Show(ammo);
                _emptySince = key == "" ? Time.time : -1f;
                _feedStart = -1f;
                if (feed && _round != null && _mag != null && _mag.TopRound(out _feedFrom, out _feedFromForward))
                    _feedStart = Time.time;
            }
            if (_round != null && _round.activeSelf)
            {
                Pose();
                FollowBolt();
            }
            PortLight();
        }

        /// <summary>The receiver's light: faded up while the hands play the chamber check or the inspect, off otherwise.</summary>
        private void PortLight()
        {
            if (_lightAt == null || _hands == null)
                return;
            bool want = false;
            if (_hands.isActiveAndEnabled && _hands.layerCount > 1)
            {
                int state = _hands.GetCurrentAnimatorStateInfo(1).shortNameHash;
                want = state == CheckHash || state == CheckCaughtHash || state == LookHash;
            }
            if (!want && (_light == null || !_light.enabled))
                return;
            if (_light == null)
            {
                var go = new GameObject("peacekeeper_port_light_on");
                go.layer = _lightAt.gameObject.layer;
                go.transform.SetParent(_lightAt, false);
                _light = go.AddComponent<Light>();
                _light.type = LightType.Point;
                _light.range = LightRange;
                _light.color = new Color(1f, 0.93f, 0.82f);
                _light.shadows = LightShadows.None;
                _light.intensity = 0f;
            }
            _light.enabled = true;
            _light.intensity = Mathf.MoveTowards(_light.intensity, want ? LightIntensity : 0f, LightIntensity * LightFade * Time.deltaTime);
            if (!want && _light.intensity <= 0f)
                _light.enabled = false;
        }

        // Shown and hidden with the bolt it sits against (a gun on your back is switched off in first person, see
        // PeacekeeperMagRounds.FollowBody)
        private Renderer _bolt;
        private GameObject _followed;
        private bool _hidden;

        private void FollowBolt()
        {
            if (_bolt == null)
                _bolt = GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("weapon_peacekeeper_port_bolt"));
            bool hide = _bolt != null && (!_bolt.enabled || _bolt.forceRenderingOff);
            if (hide == _hidden && _followed == _round)
                return;
            _hidden = hide;
            _followed = _round;
            PeacekeeperMagRounds.Hide(_round, hide);
        }

        private void Show(Ammo ammo)
        {
            if (_round != null)
                _round.SetActive(false);
            _round = null;
            if (ammo == null)
                return;
            GameObject template = PeacekeeperMagRounds.Template(ammo);
            if (template == null)
                return;
            if (!_spare.TryGetValue(template.name, out GameObject round) || round == null)
            {
                round = Instantiate(template, _chamber.parent, false);
                round.name = "peacekeeper_chamber_round";
                foreach (Transform t in round.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = _chamber.gameObject.layer;
                round.transform.localScale = Vector3.one;
                _spare[template.name] = round;
            }
            round.SetActive(true);
            _round = round;
        }

        /// <summary>Its head on the chamber marker, its tip along the bore; while feeding, on its way up from the magazine.</summary>
        private void Pose()
        {
            var shape = _round.GetComponent<PeacekeeperMagRounds.RoundShape>();
            if (shape == null)
                return;
            Vector3 forward = (_tip.position - _chamber.position).normalized;
            Vector3 centre = _chamber.position + forward * (shape.Length * 0.5f);
            Vector3 up = _up != null ? (_up.position - _chamber.position).normalized : Vector3.up;
            if (_feedStart >= 0f)
            {
                float t = (Time.time - _feedStart) / FeedTime;
                if (t >= 1f)
                    _feedStart = -1f;
                else
                {
                    // Forward off the magazine, then up the ramp into the chamber: eased, the nose rising first
                    float s = t * t * (3f - 2f * t);
                    Vector3 from = _feedFrom;
                    Vector3 mid = Vector3.Lerp(from, centre, 0.5f) - up * 0.004f;
                    centre = Vector3.Lerp(Vector3.Lerp(from, mid, s), Vector3.Lerp(mid, centre, s), s);
                    Vector3 nose = Vector3.Slerp(_feedFromForward, forward, Mathf.Clamp01(s * 1.4f)) + up * (0.25f * Mathf.Sin(s * Mathf.PI));
                    forward = nose.normalized;
                }
            }
            Transform parent = _round.transform.parent;
            Quaternion turn = Quaternion.FromToRotation(shape.TipAxis, parent.InverseTransformDirection(forward));
            _round.transform.localRotation = turn;
            _round.transform.localPosition = parent.InverseTransformPoint(centre) - turn * shape.Centre;
        }

        private void OnDisable()
        {
            if (_light != null)
            {
                _light.intensity = 0f;
                _light.enabled = false;
            }
            if (_round != null)
                _round.SetActive(false);
            _round = null;
            _shown = "";
            _feedStart = -1f;
        }
    }
}
