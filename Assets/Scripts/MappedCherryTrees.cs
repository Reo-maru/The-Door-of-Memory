using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Kind = JapanLandCover.Kind;

internal static class MappedCherryTrees
{
    static (double lon,double lat,int seed)[] mapped;
    // Simplified outline of Umekoji's central lawn (OSM way 370376532).
    // Its manager identifies 27 cherry cultivars around this lawn. The positions
    // interpolated on that perimeter illustrate the planting, not individual surveys.
    static readonly (double lon,double lat)[] Lawn = {
        (135.74696,34.98703),(135.74770,34.98715),(135.74812,34.98714),(135.74842,34.98703),
        (135.74866,34.98688),(135.74872,34.98673),(135.74870,34.98654),(135.74864,34.98637),
        (135.74849,34.98622),(135.74833,34.98615),(135.74819,34.98625),(135.74777,34.98635),
        (135.74738,34.98642),(135.74721,34.98641),(135.74698,34.98635),(135.74682,34.98640),
        (135.74675,34.98650),(135.74673,34.98666),(135.74693,34.98670),(135.74699,34.98678)
    };

    static (double lon,double lat,int seed)[] Read()
    {
        var asset=Resources.Load<TextAsset>("MemoryDoorJapan/CherryTrees");
        var rows=new List<(double lon,double lat,int seed)>();
        if (!asset) return rows.ToArray();
        foreach (var line in asset.text.Split('\n'))
        {
            var columns=line.Split('\t');
            if (columns.Length!=3 || !long.TryParse(columns[0],out long id) ||
                !double.TryParse(columns[1],NumberStyles.Float,CultureInfo.InvariantCulture,out double lon) ||
                !double.TryParse(columns[2],NumberStyles.Float,CultureInfo.InvariantCulture,out double lat)) continue;
            rows.Add((lon,lat,(int)((id^(id>>32)) & int.MaxValue)));
        }
        rows.Sort((a,b)=>a.lat.CompareTo(b.lat));
        return rows.ToArray();
    }

    static int FirstLatitude(double latitude)
    {
        int lower=0,upper=mapped.Length;
        while (lower<upper)
        {
            int middle=lower+(upper-lower)/2;
            if(mapped[middle].lat<latitude) lower=middle+1;
            else upper=middle;
        }
        return lower;
    }

    internal static void Place(JapanLandCover.Map map, double lon,double lat,int radius,
        List<(Vector2 point, Kind kind, int seed)> vegetation)
    {
        const double metresPerDegree=111319.49;
        double east=metresPerDegree*Math.Cos(lat*Math.PI/180d);
        Vector2 Site(double longitude,double latitude) =>
            new Vector2((float)((longitude-lon)*east),(float)((latitude-lat)*metresPerDegree));

        // Outside documented sites, use a small deterministic share of broadleaf trees
        // on the sunny margins of woodland or next to a mapped street. Leave dense
        // interiors and all fruit trees, scrub, and conifers as originally generated.
        bool IsEdge(float x,float y) => map.At(x,y)==Kind.Grass || map.OpenSurfaceMask(x,y)==255;
        for(int i=0;i<vegetation.Count;i++)
        {
            var s=vegetation[i];
            if (s.kind!=Kind.Wood || s.seed%6!=0 || new System.Random(s.seed).Next(5)==0) continue;
            var p=s.point;
            if (IsEdge(p.x+15,p.y) || IsEdge(p.x-15,p.y) || IsEdge(p.x,p.y+15) || IsEdge(p.x,p.y-15) ||
                map.NearGroundPath(p,17f))
                vegetation[i]=(p,Kind.Cherry,s.seed);
        }

        var trunks=new List<(Vector2 point,Kind kind,int seed)>();
        void Add(Vector2 at,int seed,bool inferred)
        {
            if (Mathf.Abs(at.x)>radius || Mathf.Abs(at.y)>radius || at.sqrMagnitude<10f*10f ||
                map.BlocksTree(at)) return;
            if (inferred && map.At(at.x,at.y)!=Kind.Grass && map.At(at.x,at.y)!=Kind.Wood) return;
            foreach (var existing in trunks)
                if ((at-existing.point).sqrMagnitude < (inferred?64f:2.25f)) return;
            trunks.Add((at,Kind.Cherry,seed));
            vegetation.RemoveAll(v=>(v.kind==Kind.Wood || v.kind==Kind.Scrub || v.kind==Kind.Cherry) &&
                (v.point-at).sqrMagnitude<16f);
        }
        if(mapped==null) mapped=Read();
        double reach=radius/metresPerDegree;
        for(int i=FirstLatitude(lat-reach);i<mapped.Length && mapped[i].lat<=lat+reach;i++)
        {
            var tree=mapped[i];
            if (Math.Abs(tree.lon-lon)*east<=radius) Add(Site(tree.lon,tree.lat),tree.seed,false);
        }

        var centre=Site(135.74765,34.98667);
        bool nearLawn=Mathf.Abs(centre.x)<=radius+110 && Mathf.Abs(centre.y)<=radius+85;
        for(int i=0;nearLawn && i<Lawn.Length;i++)
        {
            var a=Lawn[i]; var b=Lawn[(i+1)%Lawn.Length];
            var start=Site(a.lon,a.lat); var finish=Site(b.lon,b.lat);
            int count=Mathf.Max(1,Mathf.RoundToInt(Vector2.Distance(start,finish)/13f));
            for(int j=0;j<count;j++)
            {
                var p=Vector2.Lerp(start,finish,(j+.5f)/count);
                p+=4.5f*(centre-p).normalized;
                Add(p,796051+i*541+j*37,true);
            }
        }
        vegetation.AddRange(trunks);
    }
}
