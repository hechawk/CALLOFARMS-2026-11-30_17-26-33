using UnityEngine;

// Keeps something standing on the map or a building: it moves along when that changes size, and falls when it's gone.
public class Footing
{
    private const float Gravity = 20f;

    private Transform floor;
    private Matrix4x4 floorPlace;
    private Vector3 floorSpot;      // where on the floor it stands
    private float fallSpeed;

    public bool Falling => fallSpeed > 0f;

    // Call every physics step. up and down: how much higher or lower the ground may be without falling.
    // follow: also move to that height, for things that walk.
    public void Step(Transform body, float up, float down, bool follow)
    {
        if (floor != null && floor.localToWorldMatrix != floorPlace)
        {
            body.position = floor.TransformPoint(floorSpot);
            Physics.SyncTransforms();
        }

        float step = fallSpeed * Time.fixedDeltaTime;
        if (PlaceObjectEffect.TryHit(body.position + Vector3.up * up, Vector3.down, up + Mathf.Max(down, 0.05f + step), out RaycastHit ground))
        {
            if (Falling || follow) body.position = ground.point;
            fallSpeed = 0f;
            Remember(ground.collider.transform, body.position);
            return;
        }
        floor = null;
        fallSpeed += Gravity * Time.fixedDeltaTime;
        body.position += Vector3.down * step;
    }

    // After walking to another place on the same floor
    public void Moved(Transform body)
    {
        if (floor != null) Remember(floor, body.position);
    }

    private void Remember(Transform on, Vector3 position)
    {
        floor = on;
        floorPlace = on.localToWorldMatrix;
        floorSpot = on.InverseTransformPoint(position);
    }
}
