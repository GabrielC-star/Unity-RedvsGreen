using UnityEngine;

// Keep the imported visual on the ground without moving the NavMesh agent.
[DisallowMultipleComponent]
public class GolemGrounding : MonoBehaviour
{
    [SerializeField] Transform m_ModelRoot;
    [SerializeField, Min(0f)] float m_GroundClearance = 0.05f;
    readonly Vector3[] supportPoints = new Vector3[9];
    Vector3 restPosition;
    bool initialized;

    void Awake() { Initialize(); }

    void Initialize()
    {
        if (m_ModelRoot == null || m_ModelRoot == transform) return;
        // The FBX also contains a cube, a puddle and a fallen character.
        // Use the largest mesh (the golem), rather than those export props.
        MeshFilter body = null;
        float largest = 0f;
        foreach (var mesh in m_ModelRoot.GetComponentsInChildren<MeshFilter>())
        {
            var renderer = mesh.GetComponent<Renderer>();
            if (mesh.sharedMesh == null || renderer == null) continue;
            var size = renderer.bounds.size;
            float volume = size.x * size.y * size.z;
            if (volume <= largest) continue;
            largest = volume;
            body = mesh;
        }
        if (body == null) return;

        Bounds meshBounds = body.sharedMesh.bounds;
        var bounds = new Bounds();
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            Vector3 point = transform.InverseTransformPoint(body.transform.TransformPoint(corner));
            if (i == 0) bounds = new Bounds(point, Vector3.zero);
            else bounds.Encapsulate(point);
        }
        Vector3 shift = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z);
        m_ModelRoot.position += transform.TransformVector(shift);
        restPosition = m_ModelRoot.localPosition;
        int index = 0;
        // Sample the footprint as well as its centre: a centre-only ray misses
        // the uphill edge of this large, rigid model.
        for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
                supportPoints[index++] = new Vector3(x * bounds.extents.x, 0f, z * bounds.extents.z);
        initialized = true;
    }

    void LateUpdate()
    {
        if (!initialized) return;
        float lift = float.NegativeInfinity;
        foreach (var localPoint in supportPoints)
        {
            Vector3 point = transform.TransformPoint(localPoint);
            foreach (var hit in Physics.RaycastAll(point + Vector3.up * 10f, Vector3.down, 20f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(transform) || hit.normal.y < 0.5f ||
                    hit.collider.GetComponentInParent<ArmyElement>() != null ||
                    hit.collider.GetComponentInParent<Missile>() != null ||
                    hit.collider.GetComponentInParent<Rocket>() != null) continue;
                lift = Mathf.Max(lift, hit.point.y + m_GroundClearance - point.y);
            }
        }
        if (float.IsNegativeInfinity(lift)) return;
        // Absolute offset from the rest pose, so the correction never accumulates.
        m_ModelRoot.localPosition = restPosition +
            transform.InverseTransformVector(Vector3.up * lift);
    }
}
