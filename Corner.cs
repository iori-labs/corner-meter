using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Text;
using Microsoft.Win32;
using System.Reflection;
[assembly:AssemblyTitle("CornerMeter")]
[assembly:AssemblyDescription("桌面资源监控")]
[assembly:AssemblyVersion("1.3.0.0")]

internal sealed class Overlay : Form {
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Blend { public byte op,flags,alpha,format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref Point pt,ref Size size,IntPtr source,ref Point zero,int key,ref Blend blend,int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr wnd,out RECT rc);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr wnd,StringBuilder cls,int length);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x,int y,int w,int height,uint flags);
    [StructLayout(LayoutKind.Sequential)] struct RECT {public int l,t,r,b;}
    protected override CreateParams CreateParams{
        get{
            var p=base.CreateParams;
            // The transparent style is removed while the position is unlocked.
            p.ExStyle|=0x80000|0x80|0x08000000;
            if(locked)p.ExStyle|=0x20;
            return p;
        }
    }
    protected override bool ShowWithoutActivation { get{return true;} }
    public Overlay(){
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
        Text="CornerMeter";Size=new Size(1,1);
    }
    internal static bool Covers(IntPtr hwnd, Rectangle screen){
        RECT rc;
        if(hwnd==IntPtr.Zero || !GetWindowRect(hwnd,out rc) ||
            rc.l>screen.Left || rc.t>screen.Top || rc.r<screen.Right || rc.b<screen.Bottom)return false;
        var cls=new StringBuilder(128);
        GetClassName(hwnd,cls,cls.Capacity);
        string name=cls.ToString();
        return name!="Progman" && name!="WorkerW" && name!="Shell_TrayWnd" && name!="Shell_SecondaryTrayWnd";
    }
    public static bool Fullscreen(){return Covers(GetForegroundWindow(),Screen.PrimaryScreen.Bounds);}
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindow(string name,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string name,string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

    bool locked=true,dragging,docked,compact;
    Point? anchor;
    Point offset,dragOrigin;
    public event Action PositionSaved;

    public string PositionSetting {
        get {
            if(!anchor.HasValue)return "";
            return (docked?"bar=":"desk=")+anchor.Value.X+","+anchor.Value.Y;
        }
    }
    public void RestorePosition(string settings){
        foreach(string line in settings.Split('\n')){
            if(!line.StartsWith("bar=") && !line.StartsWith("desk="))continue;
            string[] coords=line.Substring(line.IndexOf('=')+1).Split(',');
            int x,y;
            if(coords.Length==2 && int.TryParse(coords[0],out x) && int.TryParse(coords[1],out y)
                && x>=0 && x<100000 && y>=0 && y<100000){
                anchor=new Point(x,y);
                docked=line.StartsWith("bar=");
            }
        }
    }
    public void ResetPosition(){
        anchor=null;
        docked=false;
    }
    public void SetLocked(bool value){
        locked=value;
        if(locked && dragging){
            Capture=false;
            dragging=false;
        }
        Cursor=locked?Cursors.Default:Cursors.SizeAll;
        int style=GetWindowLong(Handle,-20);
        SetWindowLong(Handle,-20,locked?style|0x20:style&~0x20);
    }
    static Rectangle Taskbar(out Rectangle tray){
        tray=Rectangle.Empty;
        IntPtr bar=FindWindow("Shell_TrayWnd",null);
        RECT r;
        if(bar==IntPtr.Zero || !IsWindowVisible(bar) || !GetWindowRect(bar,out r))return Rectangle.Empty;
        Rectangle rect=Rectangle.Intersect(Screen.PrimaryScreen.Bounds,Rectangle.FromLTRB(r.l,r.t,r.r,r.b));
        if(rect.Height<24 || rect.Width<rect.Height)return Rectangle.Empty;
        IntPtr notify=FindWindowEx(bar,IntPtr.Zero,"TrayNotifyWnd",null);
        if(notify!=IntPtr.Zero && GetWindowRect(notify,out r))tray=Rectangle.FromLTRB(r.l,r.t,r.r,r.b);
        return rect;
    }
    static Point Fit(Rectangle area,Size size,Point pt){
        return new Point(Math.Max(area.Left,Math.Min(area.Right-size.Width,pt.X)),
                         Math.Max(area.Top,Math.Min(area.Bottom-size.Height,pt.Y)));
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);
        if(locked || e.Button!=MouseButtons.Left)return;
        offset=e.Location;
        dragOrigin=Location;
        dragging=true;
        Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);
        if(!dragging)return;
        Point cursor=PointToScreen(e.Location);
        Point pt=Fit(Screen.PrimaryScreen.Bounds,Size,new Point(cursor.X-offset.X,cursor.Y-offset.Y));
        SetWindowPos(Handle,IntPtr.Zero,pt.X,pt.Y,0,0,0x15);
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        base.OnMouseCaptureChanged(e);
        if(!Capture)dragging=false;
    }
    protected override void OnMouseUp(MouseEventArgs e){
        base.OnMouseUp(e);
        if(!dragging || e.Button!=MouseButtons.Left)return;
        Point cursor=PointToScreen(e.Location);
        dragging=false;
        Capture=false;
        if(Location==dragOrigin)return;
        Rectangle tray;
        Rectangle bar=Taskbar(out tray);
        docked=bar.Contains(cursor);
        Rectangle area=docked?bar:Screen.PrimaryScreen.WorkingArea;
        Point pt=Fit(area,Size,Location);
        anchor=new Point(area.Right-pt.X,docked?0:area.Bottom-pt.Y);
        if(PositionSaved!=null)PositionSaved();
    }
    Point Position(Rectangle area,Rectangle tray,Size size){
        int margin=(int)Math.Round(14*scale);
        Point pt=anchor.HasValue
            ? new Point(area.Right-anchor.Value.X,area.Bottom-anchor.Value.Y)
            : new Point(area.Right-size.Width-margin,area.Bottom-size.Height-margin);
        if(compact){
            pt.Y=area.Top+(area.Height-size.Height)/2;
            if(tray.IntersectsWith(area) && tray.Left-area.Left>=size.Width)
                pt.X=Math.Min(pt.X,tray.Left-size.Width-4);
        }
        return Fit(area,size,pt);
    }
    PanelArt art;
    float scale;
    bool night;
    public void Draw(Meters data,Thermal heat,bool dark,int threshold){
        if(dragging)return;
        Rectangle tray=Rectangle.Empty;
        Rectangle bar=docked?Taskbar(out tray):Rectangle.Empty;
        bool onBar=!bar.IsEmpty;
        float dpi=GetDpiForSystem()/96f;
        if(onBar)dpi=Math.Min(dpi,(bar.Height-2)/42f);
        if(art==null || dpi!=scale || night!=dark || compact!=onBar){
            if(art!=null)art.Dispose();
            night=dark;scale=dpi;compact=onBar;art=new PanelArt(scale,dark,compact);
        }
        art.Render(data,heat.Cpu,threshold);
        Size size=art.image.Size;
        Point pt=Position(onBar?bar:Screen.PrimaryScreen.WorkingArea,tray,size),zero=Point.Empty;
        var blend=new Blend{alpha=240,format=1};
        IntPtr dc=CreateCompatibleDC(IntPtr.Zero);
        if(dc==IntPtr.Zero)return;
        IntPtr bmp=art.image.GetHbitmap(Color.FromArgb(0)),before=SelectObject(dc,bmp);
        try{
            if(Bounds!=new Rectangle(pt,size))Bounds=new Rectangle(pt,size);
            if(UpdateLayeredWindow(Handle,IntPtr.Zero,ref pt,ref size,dc,ref zero,0,ref blend,2) && !Visible){
                Show();
            }
            if(Visible && (compact || !locked)){
                SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13);
            }
        }finally{SelectObject(dc,before);DeleteObject(bmp);DeleteDC(dc);}
    }
    protected override void Dispose(bool disposing){
        if(disposing && art!=null){art.Dispose();art=null;}
        base.Dispose(disposing);
    }
}

internal sealed class Corner : ApplicationContext {
    const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Prefs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CornerMeter","display.ini");
    readonly NotifyIcon tray=new NotifyIcon();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    readonly Overlay panel=new Overlay();
    readonly Meters data=new Meters();
    readonly Thermal heat=new Thermal();
    readonly EventWaitHandle restore;
    readonly ContextMenu menu=new ContextMenu();
    readonly Icon icon;
    MenuItem positionLock,toggle,night,slow,high,auto,full,temp;
    bool hidden,suspended;
    long lastThermal=-999999,lastDetect=-999999;
    readonly Stopwatch clock=Stopwatch.StartNew();
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    MenuItem Add(string text,EventHandler h){
        var item=new MenuItem(text,h);menu.MenuItems.Add(item);return item;
    }
    static string StartupCommand {get{return "\""+Application.ExecutablePath+"\"";}}
    static bool Startup(){
        try{using(var k=Registry.CurrentUser.OpenSubKey(RunPath))return k!=null && (string)k.GetValue("CornerMeter")==StartupCommand;}
        catch{return false;}
    }
    void ChangeStartup(object sender,EventArgs args){
        try{
            using(var key=Registry.CurrentUser.CreateSubKey(RunPath)){
                if(Startup())key.DeleteValue("CornerMeter",false);
                else key.SetValue("CornerMeter",StartupCommand);
            }
        } catch(Exception ex){MessageBox.Show("无法更改登录启动设置。\n"+ex.Message,"CornerMeter");}
        auto.Checked=Startup();
    }
    void Apply(object sender,EventArgs args){
        MenuItem option=(MenuItem)sender; option.Checked=!option.Checked;
        if(option==positionLock)panel.SetLocked(option.Checked);
        SaveDisplay();
        timer.Interval=slow.Checked?2000:1000;
    }
    void SaveDisplay(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(Prefs));
            File.WriteAllText(Prefs,(night.Checked?"dark\n":"")+(slow.Checked?"slow\n":"")+(high.Checked?"high\n":"")+(full.Checked?"":"nohide\n")+
                (positionLock.Checked?"":"unlocked\n")+panel.PositionSetting);
        } catch{MessageBox.Show("设置本次有效，但未能保存。","CornerMeter");}
        if(!hidden && !suspended)panel.Draw(data,heat,night.Checked,high.Checked?95:100);
    }
    void Toggle(){
        hidden=!hidden;toggle.Text=hidden?"显示监控窗":"隐藏监控窗";Tick(null,EventArgs.Empty);
    }
    internal Corner(EventWaitHandle signal){
        restore=signal;
        using(var bmp=PanelArt.Mark(32)){
            var handle=bmp.GetHicon();
            try{using(var tmp=Icon.FromHandle(handle))icon=(Icon)tmp.Clone();}
            finally{DestroyIcon(handle);}
        }
        tray.Icon=icon;tray.Text="CornerMeter · 单击显隐，右键设置";
        toggle=Add("隐藏监控窗",delegate{Toggle();});toggle.DefaultItem=true;
        Add("-",null);
        positionLock=Add("锁定位置（取消勾选后拖动）",Apply);
        Add("恢复右下角位置",delegate{panel.ResetPosition();SaveDisplay();});
        panel.PositionSaved+=SaveDisplay;
        Add("-",null);
        night=Add("深色背景",Apply);
        high=Add("按 ≥95% 统计高负载",Apply);
        slow=Add("每 2 秒刷新（默认 1 秒）",Apply);
        full=Add("全屏时自动隐藏",Apply);
        temp=Add("重新检测 CPU 温度",delegate{heat.Reset();lastDetect=-999999;lastThermal=-999999;Tick(null,EventArgs.Empty);});
        auto=Add("登录时启动",ChangeStartup);
        Add("-",null);
        Add("退出 CornerMeter",delegate{ExitThread();});
        string prefs="";
        try{if(File.Exists(Prefs))prefs=File.ReadAllText(Prefs);}catch{}
        panel.RestorePosition(prefs);
        positionLock.Checked=!prefs.Contains("unlocked");
        panel.SetLocked(positionLock.Checked);
        night.Checked=prefs.Contains("dark");
        high.Checked=prefs.Contains("high");
        slow.Checked=prefs.Contains("slow");
        full.Checked=!prefs.Contains("nohide");auto.Checked=Startup();
        menu.Popup+=delegate{
            temp.Text=heat.IsAmd?"重新检测温度（AMD CPU "+heat.Cpu.ToString("0")+"°C）":heat.Cpu>0?"重新检测温度（CPU 可用）":"重新检测 CPU 温度（正在重试）";
        };
        tray.ContextMenu=menu;tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Toggle();};
        tray.Visible=true;
        timer.Interval=slow.Checked?2000:1000;timer.Tick+=Tick;
        Tick(null,EventArgs.Empty);timer.Start();
    }
    void Tick(object sender,EventArgs args){
        if(restore.WaitOne(0)){hidden=false;toggle.Text="隐藏监控窗";}
        if(hidden || (full.Checked && Overlay.Fullscreen())){
            if(panel.Visible)panel.Hide();
            if(!suspended){data.Reset();suspended=true;tray.Text="CornerMeter · 已暂停，单击显隐";}
            return;
        }
        if(suspended){lastThermal=lastDetect=-999999;suspended=false;}
        data.Sample();
        long now=clock.ElapsedMilliseconds;
        if(now-lastThermal>=2900){
            bool scan=now-lastDetect>=60000;
            if(scan)lastDetect=now;
            heat.Refresh(scan);lastThermal=now;
        }
        int threshold=high.Checked?95:100;
        panel.Draw(data,heat,night.Checked,threshold);
        string tip="CornerMeter   平均 "+PanelArt.Percent(data.average)+"   最高 "+PanelArt.Percent(data.peak)+"\n单击显隐 · 右键设置";
        if(tray.Text!=tip)tray.Text=tip;
    }
    protected override void ExitThreadCore(){
        timer.Stop();tray.Visible=false;heat.Dispose();
        panel.Dispose();tray.Dispose();menu.Dispose();timer.Dispose();icon.Dispose();base.ExitThreadCore();
    }
    [STAThread]static void Main(){
        bool first;
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CornerMeter.Display.2B157A3D",out first)){
            if(!first){signal.Set();return;}
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var context=new Corner(signal)){Application.Run(context);}
        }
    }
}
