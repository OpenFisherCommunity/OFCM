using System.Runtime.InteropServices;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

// One unlit-by-night (non-emissive) physical sign, no trigger or collision.
// The caller chooses the road shoulder and turns local Z along the approach.
internal static class WaterStopMarker
{
    private const int Width = 640, Height = 160;
    private static readonly List<(GameObject Root, Material Paint, Texture2D Sheet)> Live = new();
    private static Mesh? _frame, _shelter;

    internal static GameObject Create(Transform parent, Vector3 worldPosition, string label, bool pier, string[] stops)
    {
        if (!parent) throw new ArgumentNullException(nameof(parent));
        var shader = Shader.Find("Standard");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("缺少站牌材质");
        var root = new GameObject("OFCM travel stop " + label);
        Material? paint = null;
        Texture2D? sheet = null;
        try
        {
            root.SetActive(false);
            root.transform.SetParent(parent, false);
            root.transform.position = worldPosition;
            if (pier && !_frame) _frame = BuildFrame();
            if (!pier && !_shelter) _shelter = BuildShelter();
            int height=pier ? Height : BoardHeight;
            // Lettering supplies exactly one RGBA32 level. LoadRawTextureData
            // validates the entire allocation before Apply can generate any mips.
            sheet = new Texture2D(Width, height, (TextureFormat)4, false, false)
                { name = "Stop enamel " + label, wrapMode = (TextureWrapMode)1 };
            var pixels = pier ? Lettering(label) : BusBoard(label,stops);
            if (pixels.Length != Width*height*4) throw new InvalidDataException("站牌像素长度异常");
            sheet.LoadRawTextureData(pixels);
            sheet.Apply(false, true);
            paint = new Material(shader) { name = "OFCM stop enamel", mainTexture = sheet };
            paint.SetFloat("_Glossiness", .22f);
            paint.SetFloat("_Metallic", .035f);
            root.AddComponent<MeshFilter>().sharedMesh = pier ? _frame! : _shelter!;
            root.AddComponent<MeshRenderer>().sharedMaterial = paint;
            root.SetActive(true);
            Live.Add((root, paint, sheet));
            return root;
        }
        catch
        {
            Object.Destroy(root);
            if (paint) Object.Destroy(paint!);
            if (sheet) Object.Destroy(sheet!);
            ReleaseFrame();
            throw;
        }
    }

    // Also reclaim a detached marker if Unity unloaded its parent before teardown.
    internal static void Release(GameObject root)
    {
        for (var i = Live.Count - 1; i >= 0; --i)
        {
            var entry = Live[i];
            if (entry.Root && entry.Root != root) continue;
            Live.RemoveAt(i);
            if (entry.Root) { entry.Root.SetActive(false); Object.Destroy(entry.Root); }
            if (entry.Paint) Object.Destroy(entry.Paint);
            if (entry.Sheet) Object.Destroy(entry.Sheet);
        }
        ReleaseFrame();
    }

    private static void ReleaseFrame()
    {
        if (Live.Count != 0) return;
        if (_frame) Object.Destroy(_frame!);
        if (_shelter) Object.Destroy(_shelter!);
        _frame = _shelter = null;
    }

    private static Mesh BuildFrame()
    {
        var vertices = new List<Vector3>();
        var faces = new List<int>();
        var uv = new List<Vector2>();
        var x = Vector3.right;
        var y = Vector3.up;
        var z = Vector3.forward;
        Vector2 Swatch(int id) => new((id+.5f)/4f, .12f);
        void Face(Vector3 p, Vector3 right, Vector3 up, int ink)
        {
            int n = vertices.Count;
            vertices.AddRange(new[] {p-right-up, p-right+up, p+right+up, p+right-up});
            if (ink == -1)
                uv.AddRange(new[] {new Vector2(.006f,.268f),new Vector2(.006f,.993f),
                                    new Vector2(.994f,.993f),new Vector2(.994f,.268f)});
            else for (int i=0; i<4; i++) uv.Add(Swatch(ink));
            faces.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});
        }
        void Box(float x0, float y0, float w, float h, float d, int ink)
        {
            var p = new Vector3(x0,y0,0);
            var a=x*(w*.5f); var b=y*(h*.5f); var c=z*(d*.5f);
            Face(p-c,a,b,ink); Face(p+c,-a,b,ink);
            Face(p-a,-c,b,ink); Face(p+a,c,b,ink);
            Face(p+b,a,c,ink); Face(p-b,a,-c,ink);
        }
        // Deep green uprights only touch the sides of the buoy, leaving its
        // centre clear on both approaches. The base sinks slightly into slopes.
        foreach (var side in new[] {-.31f,.31f})
        {
            Box(side,.91f,.066f,2.06f,.066f,2);
            Box(side,.035f,.125f,.23f,.127f,3);
            Box(side,.73f,.058f,.125f,.058f,1);
            Box(side,.79f,.06f,.052f,.06f,0);
        }
        Box(0,.916f,.72f,.054f,.054f,2);
        Box(0,2.01f,1.22f,.275f,.064f,2);
        Box(0,2.155f,1.25f,.021f,.086f,3);
        foreach (int side in new[]{-1,1})
            Face(new Vector3(0,2.01f,side*.0335f),x*(-side*.597f),y*.124f,-1);

        const int segments=48, sides=12;
        int ringStart = vertices.Count;
        for (int i=0; i<segments; ++i)
        {
            // Quarter-turn bands, four cream wraps with an orange gap between.
            int ink = (i+8)%12 < 4 ? 1 : 0;
            int first=vertices.Count;
            for (int a=i; a<=i+1; ++a)
            {
                float angle = a*(2*Mathf.PI/segments);
                var axis = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
                for (int j=0; j<sides; ++j)
                {
                    float b = j*(2*Mathf.PI/sides);
                    vertices.Add(y*1.399f + axis*(.349f+.097f*Mathf.Cos(b)) + z*(.086f*Mathf.Sin(b)));
                    uv.Add(Swatch(ink));
                }
            }
            for (int j=0; j<sides; ++j)
            {
                int v=first+j, w=first+(j+1)%sides;
                faces.AddRange(new[]{v,v+sides,w+sides,v,w+sides,w});
            }
        }
        var mesh = new Mesh {name="OFCM shared lifebuoy and wayfinding plate"};
        try
        {
            mesh.vertices=vertices.ToArray();
            mesh.triangles=faces.ToArray();
            mesh.uv=uv.ToArray();
            mesh.RecalculateNormals();
            var normals=mesh.normals;
            for (int i=0; i<segments; ++i)
            for (int end=0; end<2; ++end)
            {
                float a=(i+end)*(2*Mathf.PI/segments);
                Vector3 radial=x*Mathf.Cos(a) + y*Mathf.Sin(a);
                for (int j=0;j<sides;++j)
                {
                    float b=j*(2*Mathf.PI/sides);
                    normals[ringStart+(2*i+end)*sides+j]=(radial*(.086f*Mathf.Cos(b))+z*(.097f*Mathf.Sin(b))).normalized;
                }
            }
            mesh.normals=normals;
            mesh.RecalculateBounds();
            return mesh;
        }
        catch { Object.Destroy(mesh); throw; }
    }

    // Double-sided shelter board and slatted seat share one draw call. Local
    // +Z faces the route. Keep the entire bench behind the painted edge line.
    private const int BoardHeight=1024;
    private static Mesh BuildShelter()
    {
        var v=new List<Vector3>(); var uv=new List<Vector2>(); var f=new List<int>();
        var X=Vector3.right; var Y=Vector3.up; var Z=Vector3.forward;
        void Quad(Vector3 p,Vector3 a,Vector3 b,int color)
        {
            int n=v.Count;
            v.AddRange(new[]{p-a-b,p-a+b,p+a+b,p+a-b});
            if(color<0) uv.AddRange(new[]{new Vector2(.003f,.041f),new Vector2(.003f,.998f),
                new Vector2(.997f,.998f),new Vector2(.997f,.041f)});
            else for(int j=0;j<4;j++) uv.Add(new Vector2((color+.5f)/8,.018f));
            f.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});
        }
        void Block(float x,float y,float z,float width,float height,float depth,int color)
        {
            var p=new Vector3(x,y,z);
            var a=X*(width/2); var b=Y*(height/2); var d=Z*(depth/2);
            Quad(p-d,a,b,color);Quad(p+d,-a,b,color);Quad(p-a,-d,b,color);
            Quad(p+a,d,b,color);Quad(p+b,a,d,color);Quad(p-b,a,-d,color);
        }
        foreach(float x in new[]{.472f,-.472f,-2.06f})
        {
            Block(x,1.094f,-.116f,.071f,2.54f,.089f,0);
            Block(x,.055f,-.116f,.135f,.32f,.154f,1);
            Block(x,2.317f,.005f,.062f,.059f,.804f,0);
            Block(x,.262f,-.116f,.074f,.061f,.092f,4);
        }
        Block(-.794f,2.385f,0,2.886f,.086f,.904f,0);
        Block(-.794f,2.438f,0,2.901f,.022f,.926f,1);
        Block(-.794f,2.379f,.453f,2.864f,.034f,.01f,3);
        Block(-.794f,2.34f,.255f,2.64f,.011f,.048f,5);
        Block(0,1.462f,-.04f,.914f,1.394f,.112f,0);
        Block(0,1.462f,-.04f,.878f,1.357f,.125f,1);
        foreach(int side in new[]{1,-1})
            Quad(new Vector3(0,1.462f,-.04f+side*.064f),X*(-side*.426f),Y*.661f,-1);
        foreach(float x in new[]{-.707f,-1.832f})
        {
            Block(x,.172f,.012f,.069f,.55f,.074f,0);
            Block(x,.411f,.018f,.05f,.055f,.432f,1);
            Block(x,.657f,-.159f,.042f,.535f,.047f,0);
            Block(x,.012f,.01f,.145f,.044f,.331f,1);
        }
        for(int j=0;j<5;j++) Block(-1.27f,.46f,-.151f+.084f*j,1.428f,.043f,.076f,6+(j%2));
        for(int j=0;j<3;j++) Block(-1.27f,.653f+.106f*j,-.123f,1.428f,.094f,.041f,6+(j%2));
        var mesh=new Mesh{name="OFCM shared bus shelter"};
        try
        {
            mesh.vertices=v.ToArray();mesh.triangles=f.ToArray();mesh.uv=uv.ToArray();
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            return mesh;
        }
        catch{Object.Destroy(mesh);throw;}
    }

    private static byte[] BusBoard(string label,string[] stops)
    {
        const int height=BoardHeight;
        var pixels=new byte[Width*height*4];
        void Rect(int left,int top,int width,int h,int rgb)
        {
            for(int y=top;y<top+h;y++)
            for(int x=left;x<left+width;x++)
            {
                int k=((height-1-y)*Width+x)*4;
                pixels[k]=(byte)rgb;pixels[k+1]=(byte)(rgb>>8);
                pixels[k+2]=(byte)(rgb>>16);pixels[k+3]=255;
            }
        }
        const int blue=0x11588b,teal=0x086357,ivory=0xf8f6e9,ink=0x183d48,gold=0xefad43;
        int[] palette={0x183d44,0x718285,teal,0x39a293,gold,ivory,0x985c32,0xb57340};
        for(int j=0;j<8;j++)Rect(j*80,984,80,40,palette[j]);
        Rect(0,0,640,984,ivory);Rect(0,0,640,143,blue);Rect(0,143,640,9,gold);
        // Front-on bus pictogram, windscreen, route display, lights and tyres.
        Rect(41,22,95,89,ivory);Rect(35,31,107,74,ivory);
        Rect(61,29,55,8,blue);Rect(43,44,91,35,blue);
        foreach(int x in new[]{46,116}){Rect(x,89,14,10,blue);Rect(x,109,14,12,ivory);}
        Rect(0,152,640,112,teal);Rect(0,264,640,54,0xe0e8e3);
        Rect(0,909,640,75,ink);
        for(int j=0;j<stops.Length;j++)
        {
            int y=321+j*58;
            if(stops[j]==label)Rect(5,y,630,58,0xffe6ad);
            Rect(49,y+1,5,58,teal);Rect(40,y+18,23,23,teal);
            Rect(45,y+23,13,13,stops[j]==label?gold:ivory);
        }
        var info=new BitmapInfo{Size=40,Width=Width,Height=height,Planes=1,Bits=32};
        var dc=CreateCompatibleDC(IntPtr.Zero);
        if(dc==IntPtr.Zero)throw new InvalidOperationException("车站画布不可用");
        IntPtr bitmap=IntPtr.Zero,old=IntPtr.Zero;
        try
        {
            bitmap=CreateDIBSection(dc,ref info,0,out var bits,IntPtr.Zero,0);
            if(bitmap==IntPtr.Zero||bits==IntPtr.Zero)throw new InvalidOperationException("车站位图不可用");
            old=SelectObject(dc,bitmap);
            Marshal.Copy(pixels,0,bits,pixels.Length);SetBkMode(dc,1);
            void Text(string text,int l,int t,int r,int h,int size,int rgb,bool center=true)
            {
                var font=CreateFontW(-size,0,0,0,600,0,0,0,1,0,0,4,0,"Microsoft YaHei");
                if(font==IntPtr.Zero)throw new InvalidOperationException("车站字体不可用");
                var prev=SelectObject(dc,font);
                try
                {
                    SetTextColor(dc,(uint)(((rgb&255)<<16)|(rgb&0xff00)|((rgb>>16)&255)));
                    var box=new RectI{Left=l,Top=t,Right=r,Bottom=t+h};
                    if(DrawTextW(dc,text,-1,ref box,center?0x8825u:0x8824u)==0)
                        throw new InvalidOperationException("车站文字不可用");
                }
                finally{SelectObject(dc,prev);DeleteObject(font);}
            }
            Text("水域接驳车站",150,8,631,81,60,ivory);
            Text("WATER   SHUTTLE",150,85,631,43,27,ivory);
            Text(label,12,152,628,112,52,ivory);
            Text("停靠站点",75,264,470,54,29,ink,false);
            Text("本站",505,264,627,54,28,ink);
            for(int j=0;j<stops.Length;j++)
            {
                int top=321+j*58;
                Text(stops[j],83,top,502,58,33,ink,false);
                if(stops[j]==label)Text("●",510,top,620,58,28,teal);
            }
            Text("F   选择目的地",8,909,632,75,37,ivory);
            GdiFlush();Marshal.Copy(bits,pixels,0,pixels.Length);
            for(int k=0;k<pixels.Length;k+=4)
            {
                (pixels[k],pixels[k+2])=(pixels[k+2],pixels[k]);pixels[k+3]=255;
            }
            return pixels;
        }
        finally
        {
            if(old!=IntPtr.Zero)SelectObject(dc,old);
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    // RF4 Windows player. Rasterize once at creation into the same opaque atlas
    // as the frame. No scene camera, NGUI hierarchy, font asset or per-frame UI.
    private static byte[] Lettering(string label)
    {
        var info = new BitmapInfo { Size=40, Width=Width, Height=Height, Planes=1, Bits=32 };
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) throw new InvalidOperationException("站牌画布不可用");
        IntPtr bitmap=IntPtr.Zero, font=IntPtr.Zero, oldFont=IntPtr.Zero, oldBitmap=IntPtr.Zero;
        try
        {
            bitmap=CreateDIBSection(dc,ref info,0,out var bits,IntPtr.Zero,0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) throw new InvalidOperationException("站牌位图不可用");
            oldBitmap=SelectObject(dc,bitmap);
            var pixels = new byte[Width*Height*4];
            int[] colors = {0xea5216,0xefe9d2,0x1b473d,0x53605b};
            for (int row=0; row<Height; ++row)
            for (int col=0; col<Width; ++col)
            {
                int k=(row*Width+col)*4;
                int rgb=row<40 ? colors[4*col/Width] :
                    (row is 46 or 47 or 154 or 155 || col is 8 or 9 or 630 or 631) ? 0xd6bd82 : colors[2];
                pixels[k]=(byte)rgb; pixels[k+1]=(byte)(rgb>>8); pixels[k+2]=(byte)(rgb>>16);
                pixels[k+3]=255;
            }
            Marshal.Copy(pixels,0,bits,pixels.Length);
            font=CreateFontW(-56,0,0,0,700,0,0,0,1,0,0,4,0,"Microsoft YaHei");
            if (font==IntPtr.Zero) throw new InvalidOperationException("站牌字体不可用");
            oldFont=SelectObject(dc,font);
            SetBkMode(dc,1);
            SetTextColor(dc,0x00d6f1fa);
            var box=new RectI {Left=16, Top=4, Right=Width-16, Bottom=114};
            // DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS
            if (DrawTextW(dc,label,-1,ref box,0x8825)==0) throw new InvalidOperationException("无法写入站名");
            GdiFlush();
            Marshal.Copy(bits,pixels,0,pixels.Length);
            for (int k=0; k<pixels.Length; k+=4)
            {
                (pixels[k],pixels[k+2])=(pixels[k+2],pixels[k]);
                pixels[k+3]=255;
            }
            return pixels;
        }
        finally
        {
            if (oldFont!=IntPtr.Zero) SelectObject(dc,oldFont);
            if (oldBitmap!=IntPtr.Zero) SelectObject(dc,oldBitmap);
            if (font!=IntPtr.Zero) DeleteObject(font);
            if (bitmap!=IntPtr.Zero) DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, Bytes, XResolution, YResolution, Used, Important;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct RectI { public int Left,Top,Right,Bottom; }
    [DllImport("gdi32")] private static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport("gdi32")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info,
        int use, out IntPtr pixels, IntPtr mapping, int offset);
    [DllImport("gdi32", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern IntPtr CreateFontW(int h,int w,int angle,int orientation,int weight,uint italic,
        uint underline,uint strike,uint charset,uint output,uint clip,uint quality,uint pitch,string face);
    [DllImport("gdi32")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr resource);
    [DllImport("gdi32")] private static extern int SetBkMode(IntPtr dc,int mode);
    [DllImport("gdi32")] private static extern uint SetTextColor(IntPtr dc,uint color);
    [DllImport("user32", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int DrawTextW(IntPtr dc,string label,int length,ref RectI rect,uint flags);
    [DllImport("gdi32")] private static extern bool GdiFlush();
    [DllImport("gdi32")] private static extern bool DeleteObject(IntPtr resource);
    [DllImport("gdi32")] private static extern bool DeleteDC(IntPtr dc);
}
