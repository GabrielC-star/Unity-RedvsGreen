using System.Collections.Generic;
using UnityEngine;

// Visual rig for the unrigged gorilla mesh. Navigation and colliders stay on
// the gameplay root; only the rendered mesh receives the animated bone poses.
[DisallowMultipleComponent]
[DefaultExecutionOrder(100)]
public class GolemWalkAnimation : MonoBehaviour
{
    [SerializeField] Transform m_ModelRoot;
    [Header("Marche sur les phalanges")]
    [SerializeField, Min(0.1f)] float m_StrideDistance = 1.6f;
    [SerializeField, Min(0f)] float m_StepHeight = 0.24f;
    [SerializeField, Min(0f)] float m_BodyBob = 0.05f;
    [SerializeField, Range(0f, 8f)] float m_BodySway = 2.5f;
    [SerializeField, Min(0.1f)] float m_BlendSpeed = 5f;
    [Header("Frappe des deux bras")]
    [SerializeField, Range(0.2f, 0.5f)] float m_ArmRaise = 0.38f;
    [SerializeField, Min(0.05f)] float m_ImpactRecovery = 0.32f;

    sealed class Limb
    {
        public Transform upper, lower, paw;
        public Vector3 shoulder, elbow, wrist, pole;
        public float upperLength, lowerLength, cycleOffset;
        public int firstBone;
        public bool front;
    }

    readonly Limb[] limbs = new Limb[4];
    Golem golem;
    GolemMovement movement;
    MeshFilter body;
    MeshRenderer originalRenderer;
    SkinnedMeshRenderer skin;
    Mesh riggedMesh;
    Transform rig, torso;
    Vector3 anchor, previousPosition, bodyPivot;
    Bounds bodyBounds;
    float cycle, walkBlend, armRaise, impactAge = 100f;
    int observedWaves;
    bool originalRendererEnabled;
    public bool IsInitialized => skin != null;
    public float WalkBlend => walkBlend;
    public float ArmRaise => armRaise;

    void Start() { Initialize(); }

    void Initialize()
    {
        if (skin != null || m_ModelRoot == null) return;
        golem = GetComponent<Golem>();
        movement = GetComponent<GolemMovement>();
        foreach (var filter in m_ModelRoot.GetComponentsInChildren<MeshFilter>())
            if (filter.sharedMesh != null && (body == null ||
                filter.sharedMesh.vertexCount > body.sharedMesh.vertexCount)) body = filter;
        if (body == null || !body.sharedMesh.isReadable)
        {
            Debug.LogWarning("Golem : activer Read/Write sur le FBX pour construire son animation.", this);
            return;
        }
        originalRenderer = body.GetComponent<MeshRenderer>();
        if (originalRenderer == null) return;
        // Grounding has centred the visual in Awake. Joint coordinates are
        // relative to the agent, independent of the FBX correction transforms.
        var vertices = body.sharedMesh.vertices;
        var positions = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            positions[i] = transform.InverseTransformPoint(body.transform.TransformPoint(vertices[i]));
            if (i == 0) bodyBounds = new Bounds(positions[i], Vector3.zero);
            else bodyBounds.Encapsulate(positions[i]);
        }
        anchor = transform.InverseTransformPoint(m_ModelRoot.position);
        rig = NewBone("Golem - articulations visuelles", transform, Vector3.zero);
        torso = NewBone("Buste", rig, Vector3.zero);
        bodyPivot = Point(0f, 0.48f, -0.06f);
        var bones = new Transform[13];
        bones[0] = torso;
        for (int i = 0; i < 4; i++)
        {
            bool front = i < 2;
            float side = i % 2 == 0 ? -1f : 1f;
            var limb = new Limb { front = front, firstBone = 1 + i * 3,
                cycleOffset = i == 0 ? 0f : i == 1 ? 0.5f : i == 2 ? 0.42f : 0.92f };
            // The sculpt is asymmetric: its right fist is farther back. Locate
            // each contact on the real geometry instead of mirroring its pose.
            limb.wrist = ContactCenter(positions, front, side < 0f);
            limb.shoulder = front ? Point(side * 0.32f, 0.67f, 0.10f) : Point(side * 0.20f, 0.46f, -0.16f);
            if (front) limb.shoulder.z = Mathf.Lerp(limb.shoulder.z, limb.wrist.z, 0.25f);
            limb.elbow = Vector3.Lerp(limb.shoulder, limb.wrist, front ? 0.55f : 0.80f);
            limb.elbow.y = bodyBounds.min.y + bodyBounds.size.y * (front ? 0.50f : 0.23f);
            if (front) limb.elbow.z += bodyBounds.size.z * 0.05f;
            limb.upperLength = Vector3.Distance(limb.shoulder, limb.elbow);
            limb.lowerLength = Vector3.Distance(limb.elbow, limb.wrist);
            limb.pole = Vector3.ProjectOnPlane(limb.elbow - limb.shoulder, limb.wrist - limb.shoulder).normalized;
            string name = (front ? "Bras" : "Patte") + (side < 0 ? " gauche" : " droite");
            limb.upper = NewBone(name, rig, limb.shoulder);
            limb.lower = NewBone(name + " - articulation", rig, limb.elbow);
            limb.paw = NewBone(name + " - appui", rig, limb.wrist);
            bones[limb.firstBone] = limb.upper;
            bones[limb.firstBone + 1] = limb.lower;
            bones[limb.firstBone + 2] = limb.paw;
            limbs[i] = limb;
        }
        var weights = new BoneWeight[vertices.Length];
        var regions = FindMeshRegions(positions, body.sharedMesh.triangles);
        for (int i = 0; i < weights.Length; i++) weights[i] = WeightFor(positions[i], regions[i]);
        var bindPoses = new Matrix4x4[bones.Length];
        for (int i = 0; i < bones.Length; i++)
            bindPoses[i] = bones[i].worldToLocalMatrix * transform.localToWorldMatrix;
        riggedMesh = Instantiate(body.sharedMesh);
        riggedMesh.name = body.sharedMesh.name + " (articulations du Golem)";
        // Bake the FBX correction transforms into our private mesh. The skinned
        // renderer then has unit scale instead of inheriting the importer's 100x.
        var toRoot = transform.worldToLocalMatrix * body.transform.localToWorldMatrix;
        var normalMatrix = toRoot.inverse.transpose;
        var normals = riggedMesh.normals;
        for (int i = 0; i < normals.Length; i++) normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;
        var tangents = riggedMesh.tangents;
        float handedness = toRoot.determinant < 0f ? -1f : 1f;
        for (int i = 0; i < tangents.Length; i++)
        {
            Vector3 direction = toRoot.MultiplyVector(tangents[i]).normalized;
            tangents[i] = new Vector4(direction.x, direction.y, direction.z, tangents[i].w * handedness);
        }
        riggedMesh.vertices = positions;
        riggedMesh.normals = normals;
        riggedMesh.tangents = tangents;
        if (handedness < 0f)
            for (int submesh = 0; submesh < riggedMesh.subMeshCount; submesh++)
            {
                var triangles = riggedMesh.GetTriangles(submesh);
                for (int i = 0; i < triangles.Length; i += 3)
                { int swap = triangles[i]; triangles[i] = triangles[i + 1]; triangles[i + 1] = swap; }
                riggedMesh.SetTriangles(triangles, submesh);
            }
        riggedMesh.RecalculateBounds();
        riggedMesh.boneWeights = weights;
        riggedMesh.bindposes = bindPoses;
        var visual = new GameObject("Golem anime");
        visual.layer = body.gameObject.layer;
        visual.transform.SetParent(transform, false);
        skin = visual.AddComponent<SkinnedMeshRenderer>();
        skin.sharedMesh = riggedMesh;
        skin.sharedMaterials = originalRenderer.sharedMaterials;
        skin.bones = bones;
        skin.rootBone = rig;
        skin.quality = SkinQuality.Bone4;
        skin.shadowCastingMode = originalRenderer.shadowCastingMode;
        skin.receiveShadows = originalRenderer.receiveShadows;
        var bounds = riggedMesh.bounds;
        bounds.Expand(bounds.size * 1.3f);
        skin.localBounds = bounds; // Includes fists raised above the head.
        originalRendererEnabled = originalRenderer.enabled;
        originalRenderer.enabled = false;
        observedWaves = golem != null ? golem.ShockwavesEmitted : 0;
        previousPosition = transform.position;
    }

    Vector3 Point(float x, float y, float z) => new Vector3(
        bodyBounds.center.x + x * bodyBounds.size.x,
        bodyBounds.min.y + y * bodyBounds.size.y,
        bodyBounds.center.z + z * bodyBounds.size.z);

    Vector3 ContactCenter(Vector3[] positions, bool front, bool left)
    {
        Vector3 sum = Vector3.zero;
        int count = 0;
        foreach (var p in positions)
            if (p.y < bodyBounds.min.y + bodyBounds.size.y * 0.15f &&
                (p.x < bodyBounds.center.x) == left &&
                (p.z > bodyBounds.center.z - bodyBounds.size.z * 0.08f) == front)
            { sum += p; count++; }
        Vector3 result = count > 0 ? sum / count : Point(left ? -0.25f : 0.25f, 0.08f, front ? 0.25f : -0.30f);
        result.y = bodyBounds.min.y + bodyBounds.size.y * 0.08f;
        return result;
    }

    static Transform NewBone(string name, Transform parent, Vector3 position)
    {
        var result = new GameObject(name).transform;
        result.SetParent(parent, false);
        result.localPosition = position;
        return result;
    }

    static float Smooth(float from, float to, float value)
    {
        float t = Mathf.InverseLerp(from, to, value);
        return t * t * (3f - 2f * t);
    }

    // Below the shoulders, the two arms are separate surface islands. Use their
    // topology instead of a Z cutoff, which would bind part of a thigh to a fist.
    int[] FindMeshRegions(Vector3[] points, int[] triangles)
    {
        float cutoff = bodyBounds.min.y + bodyBounds.size.y * 0.55f;
        var parent = new int[points.Length];
        var coincident = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        for (int i = 0; i < points.Length; i++)
        {
            if (points[i].y >= cutoff) continue;
            var key = Vector3Int.RoundToInt(points[i] * 10000f);
            if (coincident.TryGetValue(key, out int other)) parent[Root(parent, i)] = Root(parent, other);
            else coincident.Add(key, i);
        }
        for (int i = 0; i < triangles.Length; i += 3)
            for (int edge = 0; edge < 3; edge++)
            {
                int a = triangles[i + edge], b = triangles[i + (edge + 1) % 3];
                if (points[a].y < cutoff && points[b].y < cutoff)
                    parent[Root(parent, a)] = Root(parent, b);
            }
        var sums = new Dictionary<int, Vector3>();
        var counts = new Dictionary<int, int>();
        var minima = new Dictionary<int, float>();
        for (int i = 0; i < points.Length; i++)
        {
            if (points[i].y >= cutoff) continue;
            int group = Root(parent, i);
            if (!sums.ContainsKey(group)) { sums[group] = Vector3.zero; counts[group] = 0; minima[group] = float.MaxValue; }
            sums[group] += points[i]; counts[group]++;
            minima[group] = Mathf.Min(minima[group], points[i].y);
        }
        var labels = new int[points.Length];
        var boundary = new List<int>();
        for (int i = 0; i < points.Length; i++)
        {
            labels[i] = -1;
            if (points[i].y >= cutoff) continue;
            int group = Root(parent, i);
            // 0: arms, 1: hind legs/pelvis, 2: face/chest without ground contact.
            labels[i] = minima[group] > bodyBounds.min.y + bodyBounds.size.y * 0.35f ? 2 :
                sums[group].z / counts[group] > bodyBounds.center.z ? 0 : 1;
            if (points[i].y > bodyBounds.min.y + bodyBounds.size.y * 0.51f) boundary.Add(i);
        }
        for (int i = 0; i < points.Length; i++)
        {
            if (labels[i] >= 0) continue;
            float nearest = float.MaxValue;
            labels[i] = 2;
            foreach (int candidate in boundary)
            {
                float distance = (points[candidate] - points[i]).sqrMagnitude;
                if (distance < nearest) { nearest = distance; labels[i] = labels[candidate]; }
            }
        }
        return labels;
    }

    static int Root(int[] parent, int index)
    {
        while (parent[index] != index) { parent[index] = parent[parent[index]]; index = parent[index]; }
        return index;
    }

    BoneWeight WeightFor(Vector3 point, int region)
    {
        float x = (point.x - bodyBounds.center.x) / bodyBounds.extents.x;
        float y = (point.y - bodyBounds.min.y) / bodyBounds.size.y;
        bool front = region == 0;
        var limb = limbs[(front ? 0 : 2) + (x < 0f ? 0 : 1)];
        // Full weight on the low fists, but exclude the central face/chest from
        // the shoulder rotation. A constant side mask leaves stretched fingers.
        float inner = Mathf.Lerp(-0.02f, 0.40f, Smooth(0.42f, 0.68f, y));
        float side = Smooth(inner, inner + 0.24f, Mathf.Abs(x));
        float limbWeight = region == 2 ? 0f : front
            ? Mathf.Lerp(1f, side, Smooth(0.42f, 0.65f, y)) * (1f - Smooth(0.65f, 0.84f, y))
            : side * (1f - Smooth(0.37f, 0.55f, y));
        float height = bodyBounds.size.y;
        float lower = 1f - Smooth(limb.elbow.y - height * 0.10f, limb.elbow.y + height * 0.10f, point.y);
        float paw = 1f - Smooth(limb.wrist.y, limb.wrist.y + height * 0.09f, point.y);
        return new BoneWeight {
            boneIndex0 = 0, weight0 = 1f - limbWeight,
            boneIndex1 = limb.firstBone, weight1 = limbWeight * (1f - lower) * (1f - paw),
            boneIndex2 = limb.firstBone + 1, weight2 = limbWeight * lower * (1f - paw),
            boneIndex3 = limb.firstBone + 2, weight3 = limbWeight * paw
        };
    }

    void LateUpdate()
    {
        if (skin == null || Time.deltaTime <= 0f) return;
        rig.localPosition = transform.InverseTransformPoint(m_ModelRoot.position) - anchor;
        float distance = Vector3.ProjectOnPlane(transform.position - previousPosition, Vector3.up).magnitude;
        previousPosition = transform.position;
        // A teleport is not a step. A blocked agent produces no walking motion.
        if (distance > 3f * Time.deltaTime) distance = 0f;
        cycle = Mathf.Repeat(cycle + distance / m_StrideDistance, 1f);
        bool struck = golem != null && golem.ShockwavesEmitted != observedWaves;
        if (struck)
        {
            observedWaves = golem.ShockwavesEmitted;
            impactAge = 0f;
            armRaise = 0f;
        }
        else impactAge += Time.deltaTime;
        bool preparing = movement != null && movement.IsPreparingShockwave;
        if (preparing) armRaise = PreparationLift(movement.ShockwavePreparationProgress);
        else if (!struck) armRaise = Mathf.MoveTowards(armRaise, 0f, Time.deltaTime * 6f);
        float impact = 1f - Smooth(0f, m_ImpactRecovery, impactAge);
        float desiredWalk = preparing || armRaise > 0f || impact > 0f
            ? 0f : Mathf.Clamp01(distance / Time.deltaTime / 1.5f);
        walkBlend = Mathf.MoveTowards(walkBlend, desiredWalk, Time.deltaTime * m_BlendSpeed);
        ApplyPose(cycle, walkBlend, armRaise, impact);
    }

    static float PreparationLift(float progress)
    {
        if (progress < 0.65f) return Smooth(0f, 0.65f, progress);
        if (progress < 0.73f) return 1f;
        float fall = Mathf.InverseLerp(0.73f, 1f, progress);
        return 1f - fall * fall * fall;
    }

    void ApplyPose(float phase, float walking, float raising, float impact)
    {
        float wave = Mathf.Sin(phase * Mathf.PI * 2f);
        var rotation = Quaternion.Euler(-8f * raising + 5f * impact + 1.5f * walking,
            0f, wave * m_BodySway * walking);
        Vector3 offset = Vector3.up * (Mathf.Abs(wave) * m_BodyBob * walking - 0.09f * impact);
        var torsoMatrix = Matrix4x4.TRS(bodyPivot + offset, rotation, Vector3.one) * Matrix4x4.Translate(-bodyPivot);
        torso.localPosition = torsoMatrix.MultiplyPoint3x4(Vector3.zero);
        torso.localRotation = rotation;
        foreach (var limb in limbs)
        {
            Vector3 target = limb.wrist;
            float step = Mathf.Repeat(phase + limb.cycleOffset, 1f);
            const float stance = 0.64f;
            float reach = m_StrideDistance * stance * 0.5f;
            if (step < stance)
                target.z += Mathf.Lerp(reach, -reach, step / stance) * walking;
            else
            {
                float swing = (step - stance) / (1f - stance);
                target.z += Mathf.Lerp(-reach, reach, Smooth(0f, 1f, swing)) * walking;
                target.y += Mathf.Sin(swing * Mathf.PI) * m_StepHeight * (limb.front ? 1f : 0.8f) * walking;
            }
            if (limb.front)
            {
                target.y += bodyBounds.size.y * m_ArmRaise * raising;
                target.z += bodyBounds.size.z * 0.25f * raising;
            }
            SolveLimb(limb, torsoMatrix.MultiplyPoint3x4(limb.shoulder), target, rotation,
                limb.front ? raising : 0f);
        }
    }

    static void SolveLimb(Limb limb, Vector3 shoulder, Vector3 target, Quaternion bodyRotation, float fistCurl)
    {
        Vector3 toward = target - shoulder;
        float distance = Mathf.Clamp(toward.magnitude, Mathf.Abs(limb.upperLength - limb.lowerLength) + 0.001f,
            limb.upperLength + limb.lowerLength - 0.001f);
        Vector3 direction = toward.normalized;
        Vector3 pole = Vector3.ProjectOnPlane(bodyRotation * limb.pole, direction).normalized;
        if (pole.sqrMagnitude < 0.001f) pole = Vector3.ProjectOnPlane(Vector3.forward, direction).normalized;
        float along = (limb.upperLength * limb.upperLength - limb.lowerLength * limb.lowerLength + distance * distance) / (2f * distance);
        float across = Mathf.Sqrt(Mathf.Max(0f, limb.upperLength * limb.upperLength - along * along));
        Vector3 elbow = shoulder + direction * along + pole * across;
        Vector3 wrist = shoulder + direction * distance;
        limb.upper.localPosition = shoulder;
        limb.upper.localRotation = Quaternion.FromToRotation(limb.elbow - limb.shoulder, elbow - shoulder);
        limb.lower.localPosition = elbow;
        limb.lower.localRotation = Quaternion.FromToRotation(limb.wrist - limb.elbow, wrist - elbow);
        limb.paw.localPosition = wrist;
        limb.paw.localRotation = Quaternion.Slerp(Quaternion.identity, limb.lower.localRotation, fistCurl);
    }

    void OnEnable()
    {
        previousPosition = transform.position;
        walkBlend = armRaise = 0f;
        impactAge = 100f;
        if (skin == null) return;
        skin.enabled = true;
        originalRenderer.enabled = false;
        observedWaves = golem != null ? golem.ShockwavesEmitted : 0;
    }

    void OnDisable()
    {
        if (skin != null) skin.enabled = false;
        if (originalRenderer != null) originalRenderer.enabled = originalRendererEnabled;
    }

    void OnDestroy()
    {
        if (originalRenderer != null) originalRenderer.enabled = originalRendererEnabled;
        Dispose(skin != null ? skin.gameObject : null);
        Dispose(rig != null ? rig.gameObject : null);
        Dispose(riggedMesh);
    }

    static void Dispose(Object item)
    {
        if (item == null) return;
        if (Application.isPlaying) Destroy(item);
        else DestroyImmediate(item);
    }
}
