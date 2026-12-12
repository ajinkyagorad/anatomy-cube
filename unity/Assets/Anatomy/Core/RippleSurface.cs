using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Feeds ripple sources to a panel material. Each impact spawns a travelling
    /// wave packet that physically deforms the panel mesh (see RippleCommon.hlsl).
    ///
    /// Attach to a panel built with <see cref="InstrumentMesh.Grid"/> — a 2-triangle quad
    /// has nowhere to displace to, so the ripple would only show as shading.
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class RippleSurface : MonoBehaviour
    {
        public const int MaxRipples = 6;

        [Header("Wave")]
        [Tooltip("UV units per second the wavefront travels.")]
        public float Speed = 0.55f;

        [Tooltip("UV units per oscillation.")]
        public float Wavelength = 0.16f;

        [Tooltip("Amplitude halves roughly every ln(2)/Decay seconds.")]
        public float Decay = 1.7f;

        [Tooltip("Width of the wave packet around the front, in UV units.")]
        public float PacketWidth = 0.12f;

        [Header("Response")]
        [Tooltip("Object-space displacement at unit amplitude.")]
        public float Displacement = 0.012f;

        public float Refraction = 0.035f;
        public float Specular = 2.2f;

        static readonly int RippleDataId = Shader.PropertyToID("_RippleData");
        static readonly int RippleCountId = Shader.PropertyToID("_RippleCount");

        readonly Vector4[] m_Ripples = new Vector4[MaxRipples];
        Material m_Material;
        int m_Next;
        int m_Live;

        void Awake()
        {
            m_Material = GetComponent<Renderer>().sharedMaterial;
            PushSettings();

            // _RippleData / _RippleCount live outside UnityPerMaterial and are only
            // written by Strike(), so until the first touch they hold whatever was
            // left in the constant buffer. That garbage runs through the refraction
            // and specular terms and smears the entire panel. Zero them up front.
            for (int i = 0; i < MaxRipples; i++) m_Ripples[i] = Vector4.zero;
            if (m_Material != null)
            {
                m_Material.SetVectorArray(RippleDataId, m_Ripples);
                m_Material.SetInt(RippleCountId, 0);
            }
        }

        void PushSettings()
        {
            if (m_Material == null) return;
            m_Material.SetFloat("_RippleSpeed", Speed);
            m_Material.SetFloat("_RippleWavelength", Wavelength);
            m_Material.SetFloat("_RippleDecay", Decay);
            m_Material.SetFloat("_RipplePacketWidth", PacketWidth);
            m_Material.SetFloat("_RippleHeight", Displacement);
            m_Material.SetFloat("_RippleRefraction", Refraction);
            m_Material.SetFloat("_RippleSpecular", Specular);
        }

        /// <summary>Strike the panel at a UV coordinate. Amplitude 1 is a firm press.</summary>
        public void Strike(Vector2 uv, float amplitude = 1f)
        {
            if (m_Material == null) return;

            // Ring buffer: the oldest ripple is overwritten, and since amplitude
            // decays exponentially the discarded one is already inaudible.
            m_Ripples[m_Next] = new Vector4(uv.x, uv.y, Time.time, amplitude);
            m_Next = (m_Next + 1) % MaxRipples;
            m_Live = Mathf.Min(m_Live + 1, MaxRipples);

            m_Material.SetVectorArray(RippleDataId, m_Ripples);
            m_Material.SetInt(RippleCountId, m_Live);
        }

        /// <summary>Strike from a world-space point — converts through the panel's local plane.</summary>
        public void StrikeWorld(Vector3 worldPoint, float amplitude = 1f)
        {
            Vector3 local = transform.InverseTransformPoint(worldPoint);
            // Panel meshes are built on a unit quad centred at the origin.
            Strike(new Vector2(local.x + 0.5f, local.y + 0.5f), amplitude);
        }

        void OnValidate() => PushSettings();
    }
}
