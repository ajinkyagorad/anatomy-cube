namespace Anatomy
{
    /// <summary>Build boundaries. The Quest app loads all systems within one anatomical region.</summary>
    public static class AnatomyEdition
    {
#if UNITY_STANDALONE && !UNITY_EDITOR
        public static bool Desktop => true;
#else
        public static bool Desktop => false;
#endif
        public static bool PassthroughOnly => !Desktop;
        public static string MeshDisclosure => Desktop
            ? "PCVR uses higher-resolution meshes."
            : "Quest 3 uses reduced-resolution navigation meshes for mobile performance; detailed regions retain original geometry.";
    }
}
