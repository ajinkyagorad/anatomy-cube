using UnityEngine;

namespace Anatomy
{
    /// <summary>Soft click / hover for the wrist and sci-cube. Comfy, not a game HUD.</summary>
    public static class AnatomySounds
    {
        static AudioClip s_Click, s_Hover, s_LowFps;
        static AudioSource s_Src;
        static float s_LastHover;

        static void Ensure()
        {
            if (s_Src != null) return;

            s_Click = Resources.Load<AudioClip>("Click");
            s_Hover = Resources.Load<AudioClip>("Hover");

            var go = new GameObject("AnatomySounds");
            Object.DontDestroyOnLoad(go);
            s_Src = go.AddComponent<AudioSource>();
            s_Src.playOnAwake = false;
            s_Src.spatialBlend = 0f;
            s_Src.volume = 0.35f;
        }

        public static void Click()
        {
            Ensure();
            if (s_Click != null) s_Src.PlayOneShot(s_Click, 0.55f);
        }

        public static void LowFps()
        {
            Ensure();
            if(s_LowFps==null)
            {
                const int rate=24000, count=2400;
                var samples=new float[count];
                for(int i=0;i<count;i++)
                {
                    float t=(float)i/rate;
                    float envelope=Mathf.Sin(Mathf.PI*i/count);
                    samples[i]=.35f*envelope*Mathf.Sin(2*Mathf.PI*550*t);
                }
                s_LowFps=AudioClip.Create("Low FPS test beep",count,1,rate,false);
                s_LowFps.SetData(samples,0);
            }
            s_Src.PlayOneShot(s_LowFps,.7f);
        }

        public static void Hover()
        {
            if (Time.unscaledTime - s_LastHover < 0.05f) return;
            s_LastHover = Time.unscaledTime;
            Ensure();
            if (s_Hover != null) s_Src.PlayOneShot(s_Hover, 0.22f);
        }
    }
}
