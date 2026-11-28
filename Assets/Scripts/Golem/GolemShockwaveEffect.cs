using UnityEngine;

// Temporary procedural rings, independent of attack animations.
public class GolemShockwaveEffect : MonoBehaviour
{
    LineRenderer line;
    Material material;
    float started, duration, radius;
    bool preparing;
    const int Segments = 48;
    public static GolemShockwaveEffect Show(Vector3 position, float radius, float duration, bool preparing)
    {
        var go = new GameObject(preparing ? "Golem - preparation" : "Golem - onde de choc");
        go.transform.position = position;
        var effect = go.AddComponent<GolemShockwaveEffect>();
        effect.radius = radius;
        effect.duration = Mathf.Max(0.05f, duration);
        effect.preparing = preparing;
        effect.started = Time.time;
        effect.line = go.AddComponent<LineRenderer>();
        effect.line.loop = true;
        effect.line.positionCount = Segments;
        effect.line.widthMultiplier = preparing ? 0.08f : 0.2f;
        var shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader != null)
        {
            effect.material = new Material(shader);
            effect.line.sharedMaterial = effect.material;
        }
        effect.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        effect.line.receiveShadows = false;
        return effect;
    }
    void Update()
    {
        float t = Mathf.Clamp01((Time.time - started) / duration);
        if (t >= 1f) { Destroy(gameObject); return; }
        float currentRadius = preparing ? radius : Mathf.Lerp(0.1f, radius, t);
        Color color = preparing ? new Color(1f, 0.6f, 0.1f, 0.6f) : new Color(1f, 0.15f, 0.05f, 1f - t);
        line.startColor = line.endColor = color;
        for (int i = 0; i < Segments; i++)
        {
            float angle = i * 2f * Mathf.PI / Segments;
            Vector3 point = transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * currentRadius;
            float floor = float.NegativeInfinity;
            foreach (var hit in Physics.RaycastAll(point + Vector3.up * 10f, Vector3.down, 20f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<ArmyElement>() == null &&
                    hit.collider.GetComponentInParent<Missile>() == null &&
                    hit.collider.GetComponentInParent<Rocket>() == null && hit.normal.y > 0.5f)
                    floor = Mathf.Max(floor, hit.point.y);
            if (!float.IsNegativeInfinity(floor)) point.y = floor;
            line.SetPosition(i, point + Vector3.up * 0.12f);
        }
    }
    void OnDestroy() { if (material != null) Destroy(material); }
}
