using System.Collections.Concurrent;
using Unity.Collections;
using UnityEngine;

internal static class ShipContactResponse
{
    private static readonly ConcurrentDictionary<int, byte> Players = new();
    private static readonly ConcurrentDictionary<int, byte> Ships = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Initialize()
    {
        Players.Clear();
        Ships.Clear();
        Physics.ContactModifyEvent -= Modify;
        Physics.ContactModifyEventCCD -= Modify;
        Physics.ContactModifyEvent += Modify;
        Physics.ContactModifyEventCCD += Modify;
    }

    internal static void SetPlayer(Rigidbody body, Collider collider, bool registered)
    {
        SetBody(Players, body, registered);
        collider.hasModifiableContacts = registered;
    }

    internal static void SetShip(Rigidbody body, bool registered) => SetBody(Ships, body, registered);
    internal static bool IsPlayer(Rigidbody body) => body != null && Players.ContainsKey(body.GetInstanceID());

    private static void SetBody(ConcurrentDictionary<int, byte> bodies, Rigidbody body, bool registered)
    {
        int id = body.GetInstanceID();
        if (registered) bodies.TryAdd(id, 0);
        else bodies.TryRemove(id, out _);
    }

    private static void Modify(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs)
    {
        // Physics workers only read registered IDs.
        for (int i = 0; i < pairs.Length; i++)
        {
            var pair = pairs[i];
            bool firstIsShip = Ships.ContainsKey(pair.bodyInstanceID);
            bool secondIsShip = Ships.ContainsKey(pair.otherBodyInstanceID);
            if (!firstIsShip && !secondIsShip) continue;
            for (int contact = 0; contact < pair.contactCount; contact++)
                pair.SetBounciness(contact, 0f);

            if (firstIsShip && Players.ContainsKey(pair.otherBodyInstanceID))
            {
                var mass = pair.massProperties;
                mass.inverseMassScale = mass.inverseInertiaScale = 0f;
                pair.massProperties = mass;
            }
            else if (secondIsShip && Players.ContainsKey(pair.bodyInstanceID))
            {
                var mass = pair.massProperties;
                mass.otherInverseMassScale = mass.otherInverseInertiaScale = 0f;
                pair.massProperties = mass;
            }
        }
    }
}
