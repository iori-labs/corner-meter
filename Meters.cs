using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

// Windows x64. The CPU uses busy time, independent of boost frequency.
internal sealed class Meters {
    [StructLayout(LayoutKind.Sequential)]
    struct Times { public long idle,kernel,user,dpc,interrupt; public uint interrupts,pad; }
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int type, [Out] Times[] buffer, int bytes, out int used);
    [StructLayout(LayoutKind.Sequential)]
    struct Memory { public uint len,load; public ulong total,free,page,pageFree,virt,virtFree,extended; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    [DllImport("iphlpapi.dll")] static extern uint GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);

    // MIB_IF_ROW2 offsets in the Windows SDK. Only read physical Ethernet and Wi-Fi.
    [StructLayout(LayoutKind.Explicit, Size=1352)]
    struct Row {
        [FieldOffset(0)] public ulong luid;
        [FieldOffset(1128)] public uint type;
        [FieldOffset(1152)] public byte flags;
        [FieldOffset(1156)] public uint status;
        [FieldOffset(1208)] public ulong rx;
        [FieldOffset(1280)] public ulong tx;
    }
    Times[] last,now;
    bool primed;
    Dictionary<ulong,Row> oldRows=new Dictionary<ulong,Row>(), rows=new Dictionary<ulong,Row>();
    long lastTime;
    public readonly double[] cores;
    public int connected { get {return oldRows.Count;} }
    public double average=-1, peak=-1, memory=-1, down=-1, up=-1;
    public Meters(){
        int n=Environment.ProcessorCount;
        cores=new double[n]; last=new Times[n]; now=new Times[n];
    }
    public int Count(int threshold){
        int n=0;
        foreach(double x in cores) if(x>=threshold)n++;
        return n;
    }
    public void Sample(){
        int used, length=now.Length*48;
        bool ok=NtQuerySystemInformation(8,now,length,out used)==0 && used==length;
        average=peak=-1;
        if(ok && primed){
            double sum=0, max=0;
            int valid=0;
            for(int i=0;i<cores.Length;i++){
                long total=(now[i].kernel-last[i].kernel)+(now[i].user-last[i].user);
                long idle=now[i].idle-last[i].idle;
                if(total<=0 || idle<0){ cores[i]=-1; continue; }
                double x=Math.Max(0,100.0*(total-idle)/total);
                cores[i]=x; sum+=x; max=Math.Max(x,max); valid++;
            }
            if(valid!=0){average=sum/valid;peak=max;}
        }
        if(average<0) for(int j=0;j<cores.Length;j++)cores[j]=-1;
        Times[] swap=last; last=now; now=swap; primed=ok;
        Memory m=new Memory{len=64};
        memory=GlobalMemoryStatusEx(ref m) && m.total>0 ? (m.total-m.free)*100.0/m.total : -1;
        Network();
    }
    unsafe void Network(){
        IntPtr table;
        down=up=-1;
        if(GetIfTable2(out table)!=0)return;
        try{
            long stamp=Stopwatch.GetTimestamp();
            double dt=(stamp-lastTime)/(double)Stopwatch.Frequency;
            double rx=0, tx=0;
            int n=Marshal.ReadInt32(table);
            Row* p=(Row*)((byte*)table+8);
            rows.Clear();
            for(int i=0;i<n;i++){
                Row r=p[i];
                if(r.status!=1 || (r.flags & 3)!=1 || (r.type!=6 && r.type!=71))continue;
                Row before;
                if(oldRows.TryGetValue(r.luid,out before)){
                    if(r.rx>=before.rx)rx+=r.rx-before.rx;
                    if(r.tx>=before.tx)tx+=r.tx-before.tx;
                }
                rows[r.luid]=r;
            }
            if(lastTime!=0 && dt>0 && dt<15){down=rx/dt;up=tx/dt;}
            lastTime=stamp;
            var swap=oldRows;oldRows=rows;rows=swap;
        } finally {FreeMibTable(table);}
    }
    public void Reset(){primed=false;lastTime=0;oldRows.Clear();}
}

internal sealed class Thermal : IDisposable {
    // Only query ADL_PMLOG_TEMPERATURE_CPU (32). Do not substitute GFX/SoC/edge.
    // Load the AMD API by absolute system path. Rebuild both context and library
    // if a display mode change or an early logon leaves the driver unavailable.
    const int CpuChannel=32;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
    static extern IntPtr GetProcAddress(IntPtr module,string name);
    [DllImport("kernel32.dll")]static extern bool FreeLibrary(IntPtr module);
    delegate IntPtr Allocate(int bytes);
    static readonly Allocate allocator=Marshal.AllocHGlobal;
    delegate int Start(Allocate alloc,int connected,out IntPtr ctx);
    delegate int Stop(IntPtr ctx);
    delegate int Adapters(IntPtr ctx,out int count);
    delegate int Active(IntPtr ctx,int index,out int active);
    delegate int Read(IntPtr ctx,int index,[In,Out]int[] readings);
    IntPtr module,context;
    Stop stop;
    Read read;
    readonly int[] log=new int[513];
    int adapter=-1,amd=-1,failures=0;
    long nextProbe;
    readonly Stopwatch clock=Stopwatch.StartNew();
    public bool IsAmd {get{return amd>0;}}
    T Function<T>(string symbol) where T:class {
        IntPtr address=GetProcAddress(module,symbol);
        if(address==IntPtr.Zero)throw new EntryPointNotFoundException(symbol);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
    }
    int ReadChannel(int index){
        Array.Clear(log,0,log.Length);log[0]=log.Length*sizeof(int);
        if(read(context,index,log)!=0 || log[1+2*CpuChannel]!=1)return -1;
        int temp=log[2+2*CpuChannel];
        return temp>0 && temp<=130 ? temp : -1;
    }
    void Release(){
        if(context!=IntPtr.Zero){stop(context);context=IntPtr.Zero;}
        stop=null;read=null;adapter=-1;amd=-1;
        if(module!=IntPtr.Zero){FreeLibrary(module);module=IntPtr.Zero;}
    }
    public void Reset(){Release();nextProbe=0;failures=0;cpuTenths=-1;}
    public void Dispose(){Release();}
    int OpenCpu(){
        string dll=System.IO.Path.Combine(Environment.SystemDirectory,"atiadlxx.dll");
        module=LoadLibraryEx(dll,IntPtr.Zero,0x800);
        if(module==IntPtr.Zero)return -1;
        try{
            var start=Function<Start>("ADL2_Main_Control_Create");
            stop=Function<Stop>("ADL2_Main_Control_Destroy");
            var adapters=Function<Adapters>("ADL2_Adapter_NumberOfAdapters_Get");
            var active=Function<Active>("ADL2_Adapter_Active_Get");
            read=Function<Read>("ADL2_New_QueryPMLogData_Get");
            IntPtr c;
            if(start(allocator,1,out c)!=0 || c==IntPtr.Zero)return -1;
            context=c;
            int n;
            if(adapters(c,out n)!=0 || n<1 || n>128)return -1;
            // Remote displays and login transitions can mark the APU inactive.
            // Accept only a supported CPU channel, preferring the active adapter.
            for(int pass=0;pass<2;pass++){
                for(int i=0;i<n;i++){
                    int a;
                    bool connected=active(c,i,out a)==0 && a==1;
                    if(connected!=(pass==0))continue;
                    int t=ReadChannel(i);
                    if(t>0){adapter=i;return t;}
                }
            }
        }catch(EntryPointNotFoundException){}
        return -1;
    }
    int GetAmd(bool scan){
        if(adapter>=0){
            int t=ReadChannel(adapter);
            if(t>0)return t;
            Release();
        }
        if(!scan && clock.ElapsedMilliseconds<nextProbe)return -1;
        int value=OpenCpu();
        if(value>0){failures=0;nextProbe=0;return value;}
        Release();failures++;
        nextProbe=clock.ElapsedMilliseconds+(failures<=5?2900:failures<=10?9500:29500);
        return -1;
    }

    // Only poll WMI when an existing LibreHardwareMonitor process supplies CPU readings.
    // No driver, network endpoint, or external helper is started by this program.
    volatile int cpuTenths=-1;
    volatile int cpuStamp;
    int busy;
    volatile bool provider;
    public double Cpu { get {if(amd>0)return amd;return unchecked((uint)(Environment.TickCount-cpuStamp))<12000 ? cpuTenths/10.0 : -1;} }

    public void Refresh(bool detect){
        bool wasAmd=IsAmd;
        amd=GetAmd(detect);
        if(amd>0){provider=false;cpuTenths=-1;return;}
        if(wasAmd)detect=true;

        if(!detect && !provider)return;
        if(Interlocked.Exchange(ref busy,1)!=0)return;
        ThreadPool.QueueUserWorkItem(delegate {
            try{
                if(detect){
                    Process[] procs=Process.GetProcessesByName("LibreHardwareMonitor");
                    provider=procs.Length!=0;
                    foreach(Process p in procs)p.Dispose();
                }
                double t=provider ? ReadCpu() : -1;
                if(t<0)provider=false;
                cpuTenths=(int)Math.Round(t*10);cpuStamp=Environment.TickCount;
            }catch{cpuTenths=-1;provider=false;}
            finally{Interlocked.Exchange(ref busy,0);}
        });
    }
    internal static double ReadCpu(){
        double value=-1;int best=0;
        using(var s=new ManagementObjectSearcher(@"root\LibreHardwareMonitor","SELECT Name,Identifier,Value FROM Sensor WHERE SensorType='Temperature'")){
            s.Options.Timeout=TimeSpan.FromSeconds(2);
            using(var items=s.Get()){
                foreach(ManagementObject obj in items)using(obj){
                    string path=Convert.ToString(obj["Identifier"]).ToLowerInvariant();
                    string name=Convert.ToString(obj["Name"]).ToLowerInvariant();
                    if(!path.StartsWith("/amdcpu/") && !path.StartsWith("/intelcpu/"))continue;
                    int score=name.Contains("tctl/tdie")?5:name.Contains("package")?4:name.Contains("tdie")?3:name.Contains("core average")?2:name.Contains("tctl")?1:0;
                    double t=Convert.ToDouble(obj["Value"]);
                    if(t>0 && t<=130 && score>best){value=t;best=score;}
                }
            }
        }
        return value;
    }
}
