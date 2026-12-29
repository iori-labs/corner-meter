using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

internal sealed class PanelArt : IDisposable {
    public const int W=272,H=94;
    public readonly Bitmap image;
    readonly float scale;
    readonly Font regular, label, bold, chinese;
    readonly StringFormat fmt;
    readonly SolidBrush ink,muted,track,accent,orange,red,background,edge;
    static SolidBrush Brush(int rgb){return new SolidBrush(Color.FromArgb(rgb|unchecked((int)0xff000000)));}
    readonly bool compact;
    public PanelArt(float factor,bool dark,bool compact=false){
        this.compact=compact;
        scale=factor;
        image=new Bitmap((int)Math.Round(W*scale),(int)Math.Round((compact?42:H)*scale),PixelFormat.Format32bppPArgb);
        regular=new Font("Segoe UI",13f,FontStyle.Regular,GraphicsUnit.Pixel);
        bold=new Font("Segoe UI Semibold",14f,FontStyle.Regular,GraphicsUnit.Pixel);
        label=new Font("Segoe UI Semibold",11.5f,FontStyle.Regular,GraphicsUnit.Pixel);
        chinese=new Font("Microsoft YaHei UI",11.5f,FontStyle.Regular,GraphicsUnit.Pixel);
        fmt=new StringFormat(StringFormat.GenericTypographic){FormatFlags=StringFormatFlags.NoWrap,LineAlignment=StringAlignment.Center};
        ink=Brush(dark?0xF4F8FE:0x14293C);
        muted=Brush(dark?0xB4C4D7:0x51657A);
        track=Brush(dark?0x38485C:0xDDE6EE);
        accent=Brush(dark?0x70C7FF:0x1879B9);
        orange=Brush(dark?0xFFC071:0xBD640A);
        red=Brush(dark?0xFF827C:0xC33D38);
        edge=Brush(dark?0x506074:0xBBCBD9);
        background=Brush(dark?0x152132:0xF8FBFF);
    }
    public void Dispose(){
        foreach(IDisposable d in new IDisposable[]{image,regular,label,bold,chinese,fmt,ink,muted,track,accent,orange,red,background,edge})d.Dispose();
    }
    static void Round(Graphics g,Brush b,float x,float y,float w,float h,float r){
        using(var path=new GraphicsPath()){
            float d=2*r;
            path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();g.FillPath(b,path);
        }
    }
    void Text(Graphics g,string s,Font font,Brush b,float x,float y,bool right=false){
        fmt.Alignment=right?StringAlignment.Far:StringAlignment.Near;
        g.DrawString(s,font,b,new PointF(x,y),fmt);
    }
    static string Rate(double n){
        if(n<0)return "—";
        string unit=" KB/s";n/=1024;
        if(n>=1024){n/=1024;unit=" MB/s";}
        if(n>=1024){n/=1024;unit=" GB/s";}
        return n.ToString(n<10 && n>0?"0.0":"0",CultureInfo.InvariantCulture)+unit;
    }
    public static string Percent(double v){
        return v<0?"—":((v<100 && v>=99.5)?"99.9":v.ToString("0",CultureInfo.InvariantCulture))+"%";
    }
    void Arrow(Graphics g,int x,int y,int dir){
        using(var p=new Pen(accent,1.5f)){
            p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            g.DrawLine(p,x,y-5*dir,x,y+5*dir);
            g.DrawLines(p,new Point[]{new Point(x-3,y+2*dir),new Point(x,y+5*dir),new Point(x+3,y+2*dir)});
        }
    }
    public void Render(Meters m,double cpu,int threshold){
        using(Graphics g=Graphics.FromImage(image)){
            g.Clear(Color.Transparent);
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            if(compact)g.TranslateTransform(0,-8);
            float top=compact?8:0, height=compact?42:H, radius=compact?6:12;
            Round(g,edge,0,top,W,height,radius);
            Round(g,background,0.9f,top+0.9f,W-1.8f,height-1.8f,radius-0.8f);
            Text(g,"CPU",label,muted,14,19);
            Text(g,Percent(m.average),bold,ink,43,18.5f);
            Text(g,threshold==100?"满载":"≥95%",threshold==100?chinese:label,muted,98,19);
            int count=m.Count(threshold);
            Text(g,m.average<0?"—":count+"/"+m.cores.Length,bold,count>0?(threshold==100?red:orange):ink,133,18.5f);
            Text(g,"CPU",label,muted,188,19);
            double t=cpu;
            Text(g,t>0?t.ToString("0")+"°C":"—",bold,ink,W-14,18.5f,true);
            if(compact)g.TranslateTransform(0,-36);
            else DrawBars(g,m);
            Text(g,"内存",chinese,muted,14,75);
            Text(g,Percent(m.memory),regular,ink,43,75);
            Arrow(g,98,75,1);Text(g,Rate(m.down),regular,ink,109,75);
            Arrow(g,187,75,-1);Text(g,Rate(m.up),regular,ink,198,75);
        }
    }
    void DrawBars(Graphics g,Meters m){
        int n=m.cores.Length;
        float gap=n<=16?4f:1f,w=(W-28f-gap*(n-1))/n;
        for(int i=0;i<n;i++){
            float x=14+i*(w+gap);
            double v=m.cores[i];
            float h=Math.Min(26,Math.Max(2,(float)(26*v/100)));
            Round(g,track,x,34,w,26,Math.Min(3,w/2));
            if(v>0)Round(g,v>=100?red:v>=95?orange:accent,x,60-h,w,h,Math.Min(3,Math.Min(w,h)/2));
        }
    }
    public static Bitmap Mark(int size){
        var bmp=new Bitmap(size,size,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(bmp)){
            g.ScaleTransform(size/32f,size/32f);g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var bg=Brush(0x1469AE))Round(g,bg,0,0,32,32,8);
            Round(g,Brushes.White,6,15,5,10,2);
            Round(g,Brushes.White,14,6,5,19,2);
            using(var c=Brush(0x9BE2FF))Round(g,c,22,11,5,14,2);
        }
        return bmp;
    }
}
