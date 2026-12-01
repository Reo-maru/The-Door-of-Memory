using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

// Seasonal scenery, not a forecast. The observations are JMA 1991–2020 normals:
// monthly days with >=5 cm ground cover / >=3 cm new snow and normal full bloom dates.
public readonly struct MemorySeasonClimate
{
    public readonly MemoryFoliageSeason Season;
    public readonly float SnowCover, Snowfall, Blossoms, BlossomPink, SummerSun, SunElevation;

    MemorySeasonClimate(MemoryFoliageSeason season, float cover, float falling, float blossoms, float pink, float sun, float elevation)
    {
        Season=season; SnowCover=cover; Snowfall=falling; Blossoms=blossoms; BlossomPink=pink; SummerSun=sun; SunElevation=elevation;
    }

    enum SnowChange { None, Bare, Stop, Cover, Flakes, Flurry, Heavy }
    static readonly Regex SnowWords = new Regex(
        @"(?<bare>雪解け|雪どけ|雪の?ない|雪(?:景色|化粧|の積雪)?(?:に)?(?:は|が|を|の|はもう|がもう)?\s*(?:無し|なし|ない|消して|消えた|積も[らっ](?:ない|ず|ていない)|積もっていない)|積雪(?:は|が|の)?(?:ない|なし|無し))|" +
        @"(?<stop>雪(?:は|が|を|の)?\s*(?:もう)?(?:止[めまん]|や[めまん]|降ら(?:せ)?(?:ない|ず)|降って(?:いない|ない|いません)|いらな|不要|抜き|なし)|雪降り[や止]む)|" +
        @"(?<cover>雪景色|雪化粧|雪原(?![一-龥])|銀世界|雪が積(?:も|む)|雪の積も|雪[がの]残[るっ]|残雪(?![一-龥])|積雪(?![一-龥])|一面の雪)|" +
        @"(?<heavy>(?<!桜)(?<!花)(?<!くら)(?<!クラ)吹雪(?![一-龥])|大雪(?=$|[\s、。にがをでの]))|" +
        @"(?<light>粉雪|小雪(?=$|[\s、。がをの])|雪がちらつ|雪が舞)|" +
        @"(?<fall>降雪|雪(?:だるま|だより)|(?<!吹)雪(?=$|[\s、。？！はがをにのだでと])|ゆき(?:が降|を降))");
    static readonly Regex SnowOffAfter = new Regex(@"^\s*(?:は|が|を|には)?\s*(?:なし|無し|ない|のない|にしない|をやめ|ではな|じゃな|いらな|不要)");
    static readonly Regex BloomWords = new Regex(
        @"葉桜|(?:桜|さくら|サクラ)(?:並木|吹雪|の花|の季節|の時期|が?満開|が?咲|色づ|まつり|祭り|(?=$|[\s、。！はがをの]))|お?花見|花吹雪");
    static readonly Regex BloomOff = new Regex(@"^(?:は|が|を)?(?:まだ)?(?:咲か(?:ない|ず)|咲いて(?:い?ない|いません)|ない|なし|無し|不要|いらな|終わ|散っ|葉だけ|見たくない)|^いて(?:い?ない|いません)|^か(?:ない|ず)");

    internal static int BloomInstruction(string text)
    {
        int requested=0;
        foreach (Match word in BloomWords.Matches(text ?? ""))
            requested=word.Value=="葉桜" || BloomOff.IsMatch(text.Substring(word.Index+word.Length)) ? -1 : 1;
        return requested;
    }

    static SnowChange Change(Match word,string text)
    {
        if (word.Groups["bare"].Success || SnowOffAfter.IsMatch(text.Substring(word.Index+word.Length))) return SnowChange.Bare;
        if (word.Groups["stop"].Success) return SnowChange.Stop;
        if (word.Groups["cover"].Success) return SnowChange.Cover;
        if (word.Groups["heavy"].Success) return SnowChange.Heavy;
        return word.Groups["light"].Success ? SnowChange.Flurry : SnowChange.Flakes;
    }

    public static bool HasSnowInstruction(string text) => !string.IsNullOrWhiteSpace(text) && SnowWords.IsMatch(text);

    internal static bool RequestsFallingSnowAfter(string text, int position)
    {
        bool falling = false;
        foreach (Match word in SnowWords.Matches(text, position + 1))
        {
            var change = Change(word, text);
            if (change != SnowChange.Cover)
                falling = change == SnowChange.Flakes || change == SnowChange.Flurry || change == SnowChange.Heavy;
        }
        return falling;
    }
    internal static bool RequestsSnow(string text)
    {
        foreach (Match word in SnowWords.Matches(text))
            if ((int)Change(word,text)>=(int)SnowChange.Cover) return true;
        return false;
    }

    sealed class Station
    {
        public double latitude,longitude,altitude;
        public int bloomDay;
        public readonly float[] snowDays=new float[24];
    }
    static Station[] stations;
    static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    static Station[] ReadStations()
    {
        var asset=Resources.Load<TextAsset>("MemoryDoorJapan/SeasonNormals");
        if (!asset) return Array.Empty<Station>();
        var result=new List<Station>();
        foreach (var line in asset.text.Split('\n'))
        {
            if (line.Length==0 || line.StartsWith("#",StringComparison.Ordinal)) continue;
            var c=line.TrimEnd('\r').Split('\t');
            if (c.Length!=29) continue;
            var s=new Station { latitude=double.Parse(c[1],Culture), longitude=double.Parse(c[2],Culture),
                altitude=double.Parse(c[3],Culture), bloomDay=int.Parse(c[4],Culture) };
            for(int i=0;i<s.snowDays.Length;i++) s.snowDays[i]=int.Parse(c[i+5],Culture)*.1f;
            result.Add(s);
        }
        return result.ToArray();
    }

    static void Normals(double lat,double lon,double height,int month,out float coverDays,out float fallDays,out float bloomDay,out float pink)
    {
        stations ??= ReadStations();
        double cover=0, fall=0, peak=0, subtropical=0, wSnow=0, wFlowers=0;
        double eastScale=Math.Cos(lat*Math.PI/180)*111.32;
        foreach (var s in stations)
        {
            double dy=(lat-s.latitude)*111.32, dx=(lon-s.longitude)*eastScale;
            // Stations on the other side of an island or in another elevation band get much less weight.
            double dz=double.IsNaN(height) ? 0 : (height-s.altitude)*.025;
            double d2=dx*dx+dy*dy+dz*dz+4;
            double weight=1/(d2*d2);
            wSnow+=weight;
            cover+=s.snowDays[month-1]*weight;
            fall+=s.snowDays[month+11]*weight;
            if (s.bloomDay==0) continue;
            // The normal full bloom of Okinawa/Amami's Hikan cherry occurs in midwinter.
            wFlowers+=weight;
            peak+=s.bloomDay*weight;
            if (s.latitude<30 && s.bloomDay<65) subtropical+=weight;
        }
        coverDays=wSnow>0 ? (float)(cover/wSnow) : 0;
        fallDays=wSnow>0 ? (float)(fall/wSnow) : 0;
        bloomDay=wFlowers>0 ? (float)(peak/wFlowers) : 0;
        pink=wFlowers>0 ? (float)(subtropical/wFlowers) : 0;
    }

    static int RepresentativeDay(int month,string text)
    {
        if (month==0) return 0;
        var date=Regex.Match(text,@"月\s*(?<day>[0-3]?[0-9])\s*日");
        int day=date.Success ? int.Parse(date.Groups["day"].Value,Culture) :
            text.Contains("上旬") ? 5 : text.Contains("下旬") ? 25 : 15;
        return new DateTime(2001,month,Mathf.Clamp(day,1,DateTime.DaysInMonth(2001,month))).DayOfYear;
    }

    public static MemorySeasonClimate Evaluate(string memory,double latitude,double longitude,double groundMeters=double.NaN)
    {
        string text=MemoryFoliage.Normalize(memory);
        var season=MemoryFoliage.Read(text);
        int month=MemoryFoliage.Month(text);
        int day=RepresentativeDay(month,text);
        bool local=latitude>=20 && latitude<=46.5 && longitude>=122 && longitude<=154.5;
        float coverDays=0,fallDays=0,bloomDay=0,pink=0;
        if (local && season!=MemoryFoliageSeason.Unspecified)
            Normals(latitude,longitude,groundMeters,month>0 ? month : 1,out coverDays,out fallDays,out bloomDay,out pink);
        float cover=0, falling=0, flowers=0;
        if (season==MemoryFoliageSeason.Winter || month>0)
        {
            cover=Mathf.Clamp01(coverDays/29f);
            falling=Mathf.Clamp01(fallDays/14f);
            // Suppress improbable flurries in mild areas when the visitor only specifies the season.
            if (cover<.045f) cover=0;
            if (falling<.085f) falling=0;
        }
        if (bloomDay>0)
        {
            if (month>0)
            {
                // With a month alone the memory may refer to any date in it. Named dates are more specific.
                float halfWindow=Regex.IsMatch(text,@"月\s*\d+\s*日|[上中下]旬") ? 0 : 12;
                flowers=Mathf.Clamp01(1-(Mathf.Max(0,Mathf.Abs(day-bloomDay)-halfWindow)/12f));
            }
            else if (season==MemoryFoliageSeason.Spring)
                flowers=(1-pink)*(text.Contains("新緑") || text.Contains("晩春") && bloomDay<110 ? .12f : 1);
            else if (season==MemoryFoliageSeason.Winter) flowers=pink;
        }
        int bloom=BloomInstruction(text);
        if (bloom!=0) flowers=bloom>0 ? 1f : 0f;
        MemoryWeather.TryRead(text,default,out _,out int suppressSnowAt);
        int snowRequestedAt=-1;
        foreach (Match word in SnowWords.Matches(text))
        {
            var change=Change(word,text);
            if (change==SnowChange.Heavy || change==SnowChange.Flurry || change==SnowChange.Flakes)
                snowRequestedAt=word.Index;
            switch(change)
            {
                case SnowChange.Bare: cover=falling=0; break;
                case SnowChange.Stop: falling=0; break;
                case SnowChange.Cover: cover=Mathf.Max(cover,.9f); break;
                case SnowChange.Heavy: cover=Mathf.Max(cover,.82f); falling=1f; break;
                case SnowChange.Flurry: falling=.34f; break;
                case SnowChange.Flakes: falling=.73f; break;
            }
        }
        if (suppressSnowAt>snowRequestedAt) falling=0;
        float sun=0, elevation=0;
        if (season==MemoryFoliageSeason.Summer && local)
        {
            // Approximate solar declination for the remembered day, or mid-July for generic summer.
            double declination=23.44*Math.Sin(2*Math.PI*((day>0 ? day : 196)-81)/365);
            elevation=(float)(90-Math.Abs(latitude-declination));
            sun=Mathf.Lerp(.50f,1f,Mathf.InverseLerp(64,88,elevation));
        }
        return new MemorySeasonClimate(season,cover,falling,flowers,pink,sun,elevation);
    }
}
