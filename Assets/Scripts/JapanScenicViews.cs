using System.Collections.Generic;
using Unity.Mathematics;

// Land viewpoints use surveyed or mapped outdoor approaches instead of a road near a landmark's centroid.
internal static class JapanScenicViews
{
    internal static void SetMappedApproaches(JapanPlaceSearch.Place place)
    {
        // Mapped open plazas and entrance footways. Aim toward the landmark across the plaza or harbour.
        if (place.Prefecture == "大阪府" && place.Name == "ユニバーサル・スタジオ・ジャパン")
        {
            // OSM entrance plaza way 1113245197, north approach 584847225, Brighton Way
            // 41956821 and lagoon walk 312934119. Keep each candidate on its surveyed path.
            var entrance = new double2(135.43511, 34.66733);
            var hollywood = new double2(135.4339275, 34.6665459);
            place.ScenicViews = new[]
            {
                new JapanArrivalView.View(new double2(135.4361058, 34.6677963), entrance, 0,
                    "USJのエントランス前広場から入場ゲートの方向", balloonHeight: 24f, mappedFootpath: true),
                new JapanArrivalView.View(new double2(135.4358661, 34.6681685), entrance, 2,
                    "USJのエントランス北側の歩道から入場ゲートの方向", balloonHeight: 24f, mappedFootpath: true),
                new JapanArrivalView.View(new double2(135.4331882, 34.6659226), hollywood, 4,
                    "USJのブライトン・ウェイからハリウッド・ドリーム・ザ・ライドの方向", balloonHeight: 24f, mappedFootpath: true),
                new JapanArrivalView.View(new double2(135.4328554, 34.6653401), new double2(135.4318034, 34.6642800), 6,
                    "USJのラグーン沿いの園路から水辺と園内の方向", balloonHeight: 24f, mappedFootpath: true)
            };
            return;
        }
        if (place.Prefecture == "千葉県" && place.Name == "東京ディズニーランド")
        {
            place.ScenicViews = new[] { new JapanArrivalView.View(new double2(139.8800548, 35.6334990),
                new double2(139.88084, 35.63205), 0, "東京ディズニーランドの中央広場上空からシンデレラ城の方向", balloonHeight: 23f) };
            return;
        }
        if (place.Prefecture == "千葉県" && place.Name == "東京ディズニーシー")
        {
            place.ScenicViews = new[] { new JapanArrivalView.View(new double2(139.8874801, 35.6266498),
                new double2(139.8845468, 35.6256963), 0, "東京ディズニーシーの港の広場上空からプロメテウス火山の方向", balloonHeight: 25f) };
            return;
        }
        if (place.Name != "明治神宮" || place.Prefecture != "東京都" || place.Municipality != "渋谷区") return;
        // The existing gazetteer coordinate identifies the shrine itself. The public approach runs
        // through the woods east of it. Source: https://www.meijijingu.or.jp/guide/
        // OSM way 138670842 (main approach), 469908912 (Otorii), 469908924 (south approach).
        var gate = new double2(139.7013086, 35.6740966);
        var southJunction = new double2(139.7016859, 35.6740489);
        place.ScenicViews = new[]
        {
            new JapanArrivalView.View(southJunction, gate, 0, "明治神宮の南参道と正参道の合流点から大鳥居と鎮守の杜の方向"),
            new JapanArrivalView.View(new double2(139.7007262, 35.6740677), gate, 1, "明治神宮の正参道から大鳥居と鎮守の杜の方向"),
            new JapanArrivalView.View(new double2(139.7004506, 35.6740543), gate, 2, "明治神宮の正参道西側から大鳥居の方向"),
            new JapanArrivalView.View(new double2(139.7018514, 35.6735454), southJunction, 3, "明治神宮の南参道から杜に囲まれた正参道の入口へ")
        };
    }

    internal static void AddPlaces(List<JapanPlaceSearch.Place> places)
    {
        var mashu = new double2(144.5274, 43.5792);
        const string lake = "摩周湖第一展望台から湖面とカムイシュ島の方向";
        places.Add(new JapanPlaceSearch.Place("摩周湖", "北海道", "弟子屈町", "", mashu.x, mashu.y)
        {
            ScenicViews = new[]
            {
                new JapanArrivalView.View(new double2(144.50737, 43.55698), mashu, 0, lake),
                new JapanArrivalView.View(new double2(144.50756, 43.55569), mashu, 1, lake)
            }
        });

        var tonomine = new double2(134.68774, 35.15158);
        const string meadow = "砥峰高原の自然交流館前から池と草原の方向";
        places.Add(new JapanPlaceSearch.Place("砥峰高原", "兵庫県", "神河町", "", tonomine.x, tonomine.y)
        {
            ScenicViews = new[]
            {
                new JapanArrivalView.View(new double2(134.69079, 35.15283), tonomine, 0, meadow),
                new JapanArrivalView.View(new double2(134.69063, 35.15281), tonomine, 1, meadow)
            }
        });

        // Kyoto City Greenery Association park guide; OSM lawn way 370376532 and perimeter footways.
        // https://www.kyoto-ga.jp/umekouji/facilities/map/shibahu.html
        var lawn = new double2(135.74764, 34.98667);
        const string umekoji = "梅小路公園の園路から芝生広場を望む";
        places.Add(new JapanPlaceSearch.Place("梅小路公園", "京都府", "京都市下京区", "", lawn.x, lawn.y)
        {
            ScenicViews = new[]
            {
                new JapanArrivalView.View(new double2(135.7475407,34.9861621), lawn, 0, umekoji),
                new JapanArrivalView.View(new double2(135.7487709,34.9868009), lawn, 1, umekoji)
            }
        });

        // Sakai City publishes coordinates for Tojinbo and Oike. Start at the mapped land lookout
        // (OSM node 661995668) or on the landward approach, away from the water.
        // https://www.city.fukui-sakai.lg.jp/kankou/kanko-bunka/kanko/shizen/tojinbo.html
        var tojinbo = new double2(136.1256373, 36.2375756);
        var oike = new double2(136.1260450, 36.2383717);
        places.Add(new JapanPlaceSearch.Place("東尋坊", "福井県", "坂井市", "", tojinbo.x, tojinbo.y)
        {
            ScenicViews = new[]
            {
                new JapanArrivalView.View(new double2(136.125653,36.237887), oike, 0, "東尋坊の展望地点から岩壁と大池の方向"),
                new JapanArrivalView.View(new double2(136.1262361,36.23761), tojinbo, 1, "東尋坊の陸側の通路から海岸の岩場の方向")
            }
        });
    }
}
