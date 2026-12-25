using UnityEngine;
using UnityEngine.AI;

// Walks a creature around walls and up ramps and stairs, using the WalkMap. Server only.
public class Walker
{
    private const float PathInterval = 0.2f;

    private readonly Transform body;
    private readonly Footing footing = new();
    private readonly NavMeshPath path = new();
    private Vector3[] corners = System.Array.Empty<Vector3>();
    private int next;
    private float nextPath;

    // Whether the last goal can be reached. If not, it walks as close as it can get.
    public bool Reaches { get; private set; }
    public bool Arrived => next >= corners.Length;

    public Walker(Transform body)
    {
        this.body = body;
        WalkMap.Prepare();
    }

    // Call one of these every physics step
    public void Stand() => footing.Step(body, 0.6f, 0.45f, true);

    // Towards a point on the ground. Turns to where it's going, in degrees per second.
    public void WalkTo(Vector3 goal, float speed, float turnSpeed)
    {
        Stand();
        if (footing.Falling) return;

        if (Time.time >= nextPath)
        {
            nextPath = Time.time + PathInterval;
            FindPath(goal);
        }

        Vector3 way = Vector3.zero;
        while (next < corners.Length)
        {
            way = Flat(corners[next] - body.position);
            if (way.magnitude > 0.1f) break;
            next++;
        }
        if (next >= corners.Length) return;

        // Slower while still facing the other way, so it doesn't slide sideways
        TurnTo(way, turnSpeed);
        float facing = Mathf.Clamp01(Vector3.Dot(body.forward, way.normalized));
        body.position += Vector3.ClampMagnitude(way.normalized * (speed * Mathf.Lerp(0.25f, 1f, facing) * Time.fixedDeltaTime), way.magnitude);
        footing.Moved(body);
    }

    // A small push, on top of the walking
    public void Shift(Vector3 by)
    {
        if (footing.Falling) return;
        body.position += by;
        footing.Moved(body);
    }

    public void TurnTo(Vector3 direction, float turnSpeed)
    {
        direction = Flat(direction);
        if (direction.sqrMagnitude < 0.0001f) return;
        body.rotation = Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(direction), turnSpeed * Time.fixedDeltaTime);
    }

    private void FindPath(Vector3 goal)
    {
        // Keeps the old path if there's no map yet, or for a moment none here
        if (!NavMesh.SamplePosition(body.position, out NavMeshHit from, 2.5f, NavMesh.AllAreas) ||
            !NavMesh.SamplePosition(goal, out NavMeshHit to, 2.5f, NavMesh.AllAreas) ||
            !NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path)) { Reaches = false; return; }

        corners = path.corners;
        next = 1;   // the first is where it is now
        Reaches = path.status == NavMeshPathStatus.PathComplete;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
