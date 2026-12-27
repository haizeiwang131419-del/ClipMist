using System;
using System.Text;
using System.Linq;
using System.Globalization;
static class RichCopy {
    public static string Rtf(Item[] ordered){
        if(ordered.Sum(i=>(long)i.Png.Length+2L*i.Text.Length)>8*1024*1024)return "";
        var b=new StringBuilder(2*ordered.Sum(i=>i.Png.Length)+512);
        b.Append(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fnil\fcharset0 Segoe UI;}}\uc1\pard\sa90\f0\fs22 ");
        const string hex="0123456789abcdef";
        bool needPar=false;
        foreach(var i in ordered){
            if(needPar)b.Append(@"\par ");
            needPar=true;
            if(i.Png.Length>0){
                int w=i.ImageWidth,h=i.ImageHeight;
                double s=Math.Min(15,12000.0/w);
                b.AppendFormat(CultureInfo.InvariantCulture,@"{{\pict\pngblip\picw{0}\pich{1}\picwgoal{2}\pichgoal{3} ",w,h,(int)Math.Round(s*w),(int)Math.Round(s*h));
                int n=0;
                foreach(byte x in i.Png){
                    b.Append(hex[x>>4]).Append(hex[x&15]);
                    if((++n%80)==0)b.AppendLine();
                }
                b.Append("}");
                if(i.Text.Length>0)b.Append(@"\par ");
            }
            foreach(char c in i.Text.Replace("\r\n","\n").Replace('\r','\n')){
                if(c=='\n')b.Append(@"\line ");
                else if(c=='\t')b.Append(@"\tab ");
                else if(c=='\\'||c=='{'||c=='}')b.Append('\\').Append(c);
                else if(c>126 || c<32)b.Append(@"\u").Append(unchecked((short)c).ToString(CultureInfo.InvariantCulture)).Append("?");
                else b.Append(c);
            }
        }
        return b.Append("}").ToString();
    }
}
