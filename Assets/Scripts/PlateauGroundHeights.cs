using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Networking;

// PLATEAU VIEW's EPSG:4326 TMS quantized-mesh triangles carry ellipsoid heights in
// metres, the same vertical datum as CesiumGlobeAnchor and the Demo2 terrain tileset.
internal sealed class PlateauGroundHeights
{
    internal const string Service = "https://tile.plateauview.mlit.go.jp/terrain/";
    const int Zoom = 15;
    static readonly MemoryMapTileCache Cache = new MemoryMapTileCache("plateau-ground-mesh-v1");
    readonly Dictionary<Vector3Int,Tile> tiles = new Dictionary<Vector3Int,Tile>();

    static double X(double lon,int z) => (lon+180)/180*(1<<z);
    static double Y(double lat,int z) => (lat+90)/180*(1<<z);
    internal bool TryHeight(double lon,double lat,out double height)
    {
        for (int z=Zoom; z>=Zoom-1; z--)
        {
            double x=X(lon,z), y=Y(lat,z);
            var key=new Vector3Int((int)x,(int)y,z);
            if (tiles.TryGetValue(key,out var tile) && tile!=null &&
                tile.Sample((x-key.x)*32767,(y-key.y)*32767,out height)) return true;
        }
        height=double.NaN;
        return false;
    }

    internal IEnumerator Fetch(double lon,double lat,float radius)
    {
        double north=(radius+8)/110000d, east=north/Math.Cos(lat*Math.PI/180);
        var children=new List<Vector3Int>();
        for (int y=(int)Y(lat-north,Zoom); y<=(int)Y(lat+north,Zoom); y++)
        for (int x=(int)X(lon-east,Zoom); x<=(int)X(lon+east,Zoom); x++)
            children.Add(new Vector3Int(x,y,Zoom));
        double cx=X(lon,Zoom), cy=Y(lat,Zoom);
        double Distance(Vector3Int k) => Math.Pow(k.x+.5-cx,2)+Math.Pow(k.y+.5-cy,2);
        children.Sort((a,b)=>Distance(a).CompareTo(Distance(b)));
        foreach (var k in children)
        {
            yield return Load(k);
            if (tiles[k]!=null) continue;
            var parent=new Vector3Int(k.x/2,k.y/2,k.z-1);
            if (!tiles.ContainsKey(parent)) yield return Load(parent);
        }
    }

    IEnumerator Load(Vector3Int k)
    {
        var bytes=Cache.Read(k.z,k.x,k.y,out bool fresh);
        Tile tile=fresh ? Decode(bytes) : null;
        if (tile==null)
        {
            var asset=Resources.Load<TextAsset>($"MemoryDoorJapan/GroundHeights/{k.z}-{k.x}-{k.y}");
            if (asset) tile=Decode(asset.bytes);
        }
        if (tile==null)
        {
            using (var request=UnityWebRequest.Get($"{Service}{k.z}/{k.x}/{k.y}.terrain"))
            {
                request.timeout=4;
                request.SetRequestHeader("Accept","application/vnd.quantized-mesh");
                yield return request.SendWebRequest();
                if (request.result==UnityWebRequest.Result.Success)
                {
                    var downloaded=request.downloadHandler.data;
                    tile=Decode(downloaded);
                    if (tile!=null) Cache.Store(k.z,k.x,k.y,downloaded);
                }
            }
            if (tile==null && bytes!=null) tile=Decode(bytes);
        }
        tiles[k]=tile;
    }

    internal sealed class Tile
    {
        const int Cells=12;
        readonly List<int>[] cells=new List<int>[Cells*Cells];
        readonly int[][] axes;
        readonly int[] indices;
        readonly float low,range;
        static int Cell(double coordinate) => Math.Max(0,Math.Min(Cells-1,(int)(coordinate*Cells/32768)));
        internal Tile(int[][] axes,int[] indices,float low,float high)
        {
            this.axes=axes; this.indices=indices; this.low=low; range=high-low;
            for (int i=0;i<indices.Length;i+=3)
            {
                int a=indices[i],b=indices[i+1],c=indices[i+2];
                int minX=Cell(Math.Min(axes[0][a],Math.Min(axes[0][b],axes[0][c])));
                int maxX=Cell(Math.Max(axes[0][a],Math.Max(axes[0][b],axes[0][c])));
                int minY=Cell(Math.Min(axes[1][a],Math.Min(axes[1][b],axes[1][c])));
                int maxY=Cell(Math.Max(axes[1][a],Math.Max(axes[1][b],axes[1][c])));
                for(int y=minY;y<=maxY;y++) for(int x=minX;x<=maxX;x++)
                    (cells[y*Cells+x] ??= new List<int>()).Add(i);
            }
        }
        public bool Sample(double x,double y,out double z)
        {
            z=double.NaN;
            var bin=cells[Cell(y)*Cells+Cell(x)];
            if (bin==null) return false;
            var u=axes[0]; var v=axes[1]; var h=axes[2];
            foreach(int i in bin)
            {
                int a=indices[i],b=indices[i+1],c=indices[i+2];
                double det=(double)(v[b]-v[c])*(u[a]-u[c])+(double)(u[c]-u[b])*(v[a]-v[c]);
                if (det==0) continue;
                double wa=((v[b]-v[c])*(x-u[c])+(u[c]-u[b])*(y-v[c]))/det;
                double wb=((v[c]-v[a])*(x-u[c])+(u[a]-u[c])*(y-v[c]))/det;
                double wc=1-wa-wb;
                if (Math.Min(wa,Math.Min(wb,wc)) < -1e-7) continue;
                z=low+(wa*h[a]+wb*h[b]+wc*h[c])/32767*range;
                return true;
            }
            return false;
        }
    }

    internal static Tile Decode(byte[] data)
    {
        const int limit=4*1024*1024;
        if (data==null || data.Length<2 || data.Length>limit) return null;
        try
        {
            if (data[0]==31 && data[1]==139)
            {
                using var input=new GZipStream(new MemoryStream(data),CompressionMode.Decompress);
                using var output=new MemoryStream();
                var buffer=new byte[8192];
                int n;
                while ((n=input.Read(buffer,0,buffer.Length))>0)
                {
                    if (output.Length+n>limit) return null;
                    output.Write(buffer,0,n);
                }
                data=output.ToArray();
            }
            using var stream=new MemoryStream(data);
            using var read=new BinaryReader(stream);
            stream.Position=24;
            float low=read.ReadSingle(),high=read.ReadSingle();
            if (float.IsNaN(low)||float.IsNaN(high)||high<low||low < -12000||high>10000) return null;
            stream.Position=88;
            int vertices=read.ReadInt32();
            if (vertices<3 || vertices>131072 || stream.Length<92+6L*vertices+4) return null;
            var axes=new int[3][];
            for (int axis=0;axis<3;axis++)
            {
                var values=axes[axis]=new int[vertices];
                int sum=0;
                for(int j=0;j<vertices;j++)
                {
                    int v=read.ReadUInt16(); sum+=(v>>1)^-(v&1);
                    if (sum<0 || sum>32767) return null;
                    values[j]=sum;
                }
            }
            int width=vertices>65536 ? 4 : 2;
            stream.Position=(stream.Position+width-1)/width*width;
            int triangles=read.ReadInt32();
            if (triangles<1 || triangles>250000 || stream.Position+3L*width*triangles>stream.Length) return null;
            int highest=0;
            var indices=new int[triangles*3];
            for (int j=0;j<indices.Length;j++)
            {
                int code=width==2 ? read.ReadUInt16() : read.ReadInt32();
                if (code<0 || code>highest || highest-code>=vertices) return null;
                indices[j]=highest-code;
                if (code==0) highest++;
            }
            return new Tile(axes,indices,low,high);
        }
        catch (IOException) { return null; }
        catch (InvalidDataException) { return null; }
    }
}
