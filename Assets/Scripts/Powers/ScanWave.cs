using UnityEngine;

// A glowing ring that spreads out over everything around it. Only looks; put it on a sphere with the Scan Wave shader.
public class ScanWave : MonoBehaviour
{
    private static readonly int Middle = Shader.PropertyToID("_Middle"), Strength = Shader.PropertyToID("_Strength");

    private Renderer shown;
    private MaterialPropertyBlock values;
    private float range, speed, radius;

    public void Play(float range, float speed)
    {
        this.range = range;
        this.speed = speed;
        shown = GetComponent<Renderer>();
        values = new MaterialPropertyBlock();
        Show();
    }

    private void Update()
    {
        radius += speed * Time.deltaTime;
        if (radius >= range) Destroy(gameObject);
        else Show();
    }

    private void Show()
    {
        transform.localScale = Vector3.one * (radius * 2.1f + 0.1f);   // a bit bigger than the ring, so all of it is inside
        Vector3 p = transform.position;
        values.SetVector(Middle, new Vector4(p.x, p.y, p.z, radius));
        values.SetFloat(Strength, Mathf.Clamp01((range - radius) / (range * 0.4f)));   // fades out at the end
        shown.SetPropertyBlock(values);
    }
}
