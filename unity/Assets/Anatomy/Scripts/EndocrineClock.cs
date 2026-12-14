using System;
using UnityEngine;

namespace Anatomy
{
    // Five navigation chapters. Inside each, use the actual measured end of
    // every spoken phrase, including its pause, at all supported playback speeds.
    internal static class EndocrineClock
    {
        [Serializable] sealed class Record
        {
            public string lesson="";
            public int step=0;
            public float[] ends=null;
            public string[] text=null;
        }
        [Serializable] sealed class FileData { public Record[] chapters=null; }
        static Record[] chapters;
        static Record Get(string lesson,int step,out int first)
        {
            first=0;
            if(lesson!="hormone-insulin" && lesson!="hormone-vasopressin")return null;
            if(chapters==null)
            {
                var file=Resources.Load<TextAsset>("EndocrineClock");
                chapters=JsonUtility.FromJson<FileData>(file.text).chapters;
            }
            foreach(var r in chapters)
            {
                if(r.lesson!=lesson)continue;
                if(r.step==step)return r;
                first+=r.ends.Length;
            }
            return null;
        }
        public static float Read(string id,int step,float fraction,out string caption)
        {
            var r=Get(id,step,out int first);
            caption=null;
            if(r==null)return fraction;
            float seconds=fraction*(r.ends[r.ends.Length-1]+.35f), previous=0;
            for(int i=0;i<r.ends.Length;++i)
            {
                if(seconds<r.ends[i] || i==r.ends.Length-1)
                {
                    caption=r.text[i];
                    return first+i+Mathf.Min(.999f,Mathf.InverseLerp(previous,r.ends[i],seconds));
                }
                previous=r.ends[i];
            }
            return first;
        }
        public static float Mark(AnatomyCubeStory.Scenario sc,int step,int line)
        {
            var r=Get(sc.Id,step,out _);
            float a=sc.Beats[step].Start, b=step<4?sc.Beats[step+1].Start:sc.Period;
            return Mathf.Lerp(a,b,line==0?0:r.ends[line-1]/(r.ends[r.ends.Length-1]+.35f));
        }
    }
}
