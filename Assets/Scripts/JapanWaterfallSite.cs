using System.Collections.Generic;
using Unity.Mathematics;

// Surveyed waterfall coordinates and mapped approach points (longitude, latitude in WGS84).
internal sealed class JapanWaterfallSite
{
    internal readonly float HeightMeters, WidthMeters, DownstreamHeading;
    internal readonly int DropCount;
    internal float[] DropHeightsMeters { get; private set; }
    internal bool IsStepped => DropCount > 1;
    internal readonly string[] Aliases;
    internal readonly string ViewDescription;
    internal readonly double2[] Approaches;

    private JapanWaterfallSite(float height, float width, float downstreamHeading, int dropCount,
        string[] aliases, string viewDescription, params double2[] approaches)
    {
        HeightMeters = height;
        WidthMeters = width;
        DownstreamHeading = downstreamHeading;
        DropCount = dropCount;
        Aliases = aliases;
        ViewDescription = viewDescription;
        Approaches = approaches;
    }

    internal static void AddPlaces(List<JapanPlaceSearch.Place> places)
    {
        // Widths except Choshi are artistic approximations. Downstream headings follow the mapped rivers.
        // Hattan: Hidaka Kannabe Tourism Association, https://hidaka.kannabe.info/tourist_spots/
        // OSM survey node 6549191708, Inaba River way 83420211, waterside steps 713653395.
        places.Add(new JapanPlaceSearch.Place("八反の滝", "兵庫県", "豊岡市", "日高町名色", 134.6839208, 35.4900474,
            waterfall: new JapanWaterfallSite(24, 5, 56, 1, new[] {"八反滝", "日高八反滝", "八端の滝"},
                "八反の滝の滝壺へ下る遊歩道から滝正面", new double2(134.6843142, 35.4902738),
                new double2(134.6843852, 35.4903179), new double2(134.6844476, 35.4903618))));

        // Kobe City https://www.city.kobe.lg.jp/documents/4259/03nunobikih24.pdf; the group's highest fall.
        // MLIT describes five sections: https://www.kkr.mlit.go.jp/river/oyakudachi/qgl8vl0000000fne-att/sarasa84.pdf
        // OSM waterfall 4004596253, Ikuta River 1322088981, downstream footway 297907231 and steps 297907227.
        // The eastern approaches look past the mid-ravine ridge visible in the GSI elevation tiles.
        places.Add(new JapanPlaceSearch.Place("布引の滝（雄滝）", "兵庫県", "神戸市中央区", "", 135.1938545, 34.7098342,
            waterfall: new JapanWaterfallSite(43, 6, 194, 5, new[] {"布引の滝", "布引雄滝", "布引の雄滝", "布引滝"},
                "下流側の遊歩道から布引の雄滝", new double2(135.1939089, 34.7091785),
                new double2(135.1939572, 34.7093114), new double2(135.1935648, 34.7093240),
                new double2(135.1935939, 34.7092711), new double2(135.1935355, 34.7092238))));

        // Aomori Prefecture https://www.pref.aomori.lg.jp/soshiki/kotsu/ka-renkei/files/towadako.oirase.pdf
        // OSM waterfall 7294281693, Oirase River 60481324 and walking trail 111068974.
        places.Add(new JapanPlaceSearch.Place("銚子大滝", "青森県", "十和田市", "", 140.9511378, 40.4886517,
            waterfall: new JapanWaterfallSite(7, 20, 39, 1, new[] {"奥入瀬渓流の銚子大滝", "奥入瀬の銚子大滝"},
                "奥入瀬渓流の遊歩道から銚子大滝", new double2(140.9514230, 40.4888450),
                new double2(140.9514670, 40.4890350), new double2(140.9514810, 40.4886494))));

        // Mie Tourism Federation https://www.kankomie.or.jp/spot/1693 (four drops total 52.3 m).
        // Nunobiki-dani River 59236139; approximate crest near the geotagged Commons location for these falls;
        // registered lookout and the photographed sightline at https://commons.wikimedia.org/wiki/File:Nunobiki-no-taki_mie.jpg
        places.Add(new JapanPlaceSearch.Place("布引の滝", "三重県", "熊野市", "紀和町小栗須", 135.9214060, 33.8433410,
            waterfall: new JapanWaterfallSite(52.3f, 6, 166, 4, new[] {"布引滝"},
                "熊野の布引の滝の展望所から四段の滝", new double2(135.922256, 33.842438),
                new double2(135.922139, 33.843051)) { DropHeightsMeters = new[] {12f, 3.5f, 7.7f, 29.1f} }));
    }
}
