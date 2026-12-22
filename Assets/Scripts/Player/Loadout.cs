using Unity.Netcode;
using System;

[Serializable]
public struct Loadout : INetworkSerializable
{
    public bool isSet; // false until the host fills it in, so clients know when it's real
    public int head, body, leftArm, rightArm, legs; // indexes into BodyPartLibrary

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref isSet);
        serializer.SerializeValue(ref head);
        serializer.SerializeValue(ref body);
        serializer.SerializeValue(ref leftArm);
        serializer.SerializeValue(ref rightArm);
        serializer.SerializeValue(ref legs);
    }
}