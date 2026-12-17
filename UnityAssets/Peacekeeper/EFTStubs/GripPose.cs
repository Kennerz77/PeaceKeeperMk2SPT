// Written by hand from the game's serialized type tree (foregrip_all_kac_vertical_grip.bundle, 2026-12-14), the way
// tools/gen_stubs.py writes the others: same class name, assembly and serialized fields, so the game reads it as its own.
// The enums (EDoorState, EHand, EGripType) serialize as ints.
using UnityEngine;

public class GripPose : MonoBehaviour
{
    public int DoorState = 7;
    /// <summary>0 left, 1 right.</summary>
    public int Hand;
    /// <summary>0 Common, 1 Alternative, 2 UnderbarrelWeapon.</summary>
    public int GripType;
    public Transform[] FingerTransforms;
    public Quaternion[] Fingers;
    public bool DontCache;
    public bool _cached;
}
