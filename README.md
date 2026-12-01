# The-Door-of-Memory

卒業制作「記憶の扉」のUnityプロジェクトです。ぴーちゃんに行き先と情景を話し、実物のドアを通って記憶の街へ入り、同じドアから現実へ戻る体験を制作しています。

## 開く前に

- Unity **6000.4.3f1** をUnity Hubから用意します。
- Gitと**Git LFS**をインストールします。モデル・テクスチャ・日本語フォント・録音・地形タイルにはGit LFSを使用しています。
- 展示用はWindows＋Quest 3＋T265です。PCだけの確認モードもあります。機器接続や日本語音声認識は展示PCで確認してください。

```sh
git lfs install
git clone https://github.com/Reo-maru/The-Door-of-Memory.git
cd The-Door-of-Memory
git lfs pull
git lfs fsck
```

Unity Hubの「ディスクから追加」で、このフォルダを指定してください。Assetsだけを別プロジェクトへコピーせず、`Assets`・`Packages`・`ProjectSettings`を一緒に使います。起点は **`Assets/Scenes/demo2.unity`** です。`MemoryWorld.unity` は街を読み込む追加シーンです。

`Packages/com.reosan_unity.ceium` と `Packages/com.reosan_unity.cesium` は既存のローカルパッケージです。どちらも必要なので、名前が似ていても削除しないでください。

GitHubの「Download ZIP」ではLFS実体が入らない設定もあるため、上記のcloneを推奨します。

## API設定

Google/Cesiumのキーはシーンから分離し、Git管理対象に含めていません。現在使っているPCでは `Assets/StreamingAssets/MemoryDoorSecrets.local.json` に退避しています。展示PCへ引き継ぐ場合は、次の手順でコピーします。

1. 移行元と展示PCのUnityを終了します。
2. このJSONをUSBメモリ等で、展示PCのclone先の **`Assets/StreamingAssets/MemoryDoorSecrets.local.json`** へコピーします。`credentials` 配列も含め、ファイルを丸ごと移してください。GitHubのコミット・Issue・Releaseには含めません。
3. ファイル名が `.json.txt` になっていないことを確認し、Unityを開き直します。Play開始後、`Tools > Memory Demo > Project > Verify Local API Settings In Play` で接続を確認できます。キーの値はConsoleへ出力しません。

JSONの`.meta`は新しいPCのUnityが生成できます。同名の設定を `Application.persistentDataPath` に置いた環境では、そちらを優先して読み込みます。コピーが反映されない場合は、以前のローカル設定が残っていないか確認してください。

新しい環境では、この名前で次のJSONを作成できます。

```json
{
  "version": 1,
  "googlePlacesApiKey": "",
  "googleTilesApiKey": "",
  "googleStreetViewApiKey": "",
  "googleSpeechApiKey": "",
  "cesiumIonAccessToken": "",
  "credentials": []
}
```

必要な用途のキーをローカルで設定してください。Google Tiles・Street View・Speechの欄は、それらの連携を使う場合の任意設定です。移行済みJSONの`credentials`にはSceneごとの設定と元のTiles URLも含まれるため、引き継ぐときは省略しないでください。

環境変数でも指定できます。変更後はUnityとUnity Hubを再起動します。

| 用途 | 環境変数 |
| --- | --- |
| Googleの場所検索・共通キー | `MEMORY_DOOR_GOOGLE_API_KEY` |
| Googleの3D Tiles | `MEMORY_DOOR_GOOGLE_TILES_API_KEY` |
| Google Street View | `MEMORY_DOOR_GOOGLE_STREETVIEW_API_KEY` |
| Google Speech | `MEMORY_DOOR_GOOGLE_SPEECH_API_KEY` |
| Cesiumの既定トークン | `CESIUM_ION_ACCESS_TOKEN` |

Googleの用途別環境変数が未設定の場合、共通の`MEMORY_DOOR_GOOGLE_API_KEY`を使います。ローカルJSONとその`.meta`には `.gitignore` が適用されます。

AndroidビルドでローカルJSONを使う場合、StreamingAssetsの内容はビルドへ同梱されます。配布先に合わせて使用するキーの制限を設定してください。

## PCで確認する

Playを止めて `Tools > Memory Demo > PC Experience > Setup PC Experience Mode` を実行し、保存してからPlayします。操作パネルはF2で開閉できます。現行の案内では行き先と情景を一緒に話すこともできます。Windowsのマイクと日本語認識を設定してください。Macではスタッフ用の文字入力で会話を進められます。

Quest/T265を使う前は `Use Physical Quest And T265 Mode` に戻し、ドアの校正を行います。実機接続の詳細は [T265セットアップ](Tools/T265Door/SETUP_JA.txt) と [開口ポータル](Tools/T265Door/OPENING_PORTAL_JA.txt) を参照してください。過去の手順にある保存モードは作成当時の値なので、現在のInspectorと上記メニューを優先します。

## 大阪の巨大な元モデル

約6.5GBの `Assets/Osaka_Land/fbxOsaka.fbx` と対応する`.meta`は、LFSの単体上限を超えるため、同じリポジトリの **[Releases](https://github.com/Reo-maru/The-Door-of-Memory/releases)** に分割保管します。このFBX原本を参照するScene/Prefabは見つからず、Demo2を開くだけなら復元は不要です。必要な大阪のテクスチャやStreamingAssetsの街データは通常のプロジェクトに含まれます。

原本を使う場合は、Releasesの `MemoryDoor_LargeSources.tar.gz.part0001`〜`part0004`（4個、合計約5.7GB）を同じフォルダにダウンロードし、[復元手順](Tools/RepositoryTransfer/README.txt)に従ってください。復元スクリプトはGit側のmanifestと各ファイルのSHA-256を照合し、異なる既存ファイルは上書きしません。分割ファイルとmanifestは同じ版を使ってください。

## 2026-12-01の修正

- `DoorConversationSession.Cue` 等の旧録音APIと、新しい場所＋情景入力処理の不整合を修正しました。既存アセットのCue数値を維持しています。
- PC会話でQuest用の音声出力を強制していた条件を修正しました。
- 録音再生、ぴーちゃんだけの表示、PCの気球操作、Quest用の会話処理を共存させました。
- 既存ボタンを診断・再読込・必要時のみ修復するメニューを `Tools > Memory Demo > Repair` に追加しました。
- APIキーのローカル設定への移行メニューを `Tools > Memory Demo > Project` に追加しました。

UnityのScene/Prefab YAMLを手書きで変更せず、必要な保存にはUnity Editor APIを使います。生成キャッシュ、ビルド出力、作業用バックアップ、無関係なプロジェクトはGitの対象外です。

このMacのUnity Editorで、実際の渋谷検索を含むPC往復テスト36項目が通りました。会話、街への入場、帰還、再入場、追加シーンの再読込、気球移動と座標の追従を確認しています。ローカルAPI設定もPlay中に解決でき、共有assetへキーを書き戻さないことを確認しました。

既存の非推奨API警告15件、TouchDesigner未接続時のOSC警告、一部の国土地理院画像タイルの404応答は残っています。Quest・T265・Windows音声認識の実機動作は未検証です。詳しい確認範囲は [修正・検証記録](Docs/REPAIR_2026-12-01.txt) を参照してください。

## データの出典

街の表示には国土交通省Project PLATEAUのデータ等を使用しています。各データに付属する出典・ライセンスと、アプリ内の出典表示を保持してください。ぴーちゃんモデル・提供音声・その他アセットの権利は各権利者に帰属します。
