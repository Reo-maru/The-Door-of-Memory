巨大な元モデルの保管・復元

Assets/Osaka_Land/fbxOsaka.fbx は約6.5GBあり、GitHub LFSの単体上限を超えます。
このFBXと対応する.metaは通常のGitから除外し、GitHub Releasesへ一緒に分割保管します。
新規cloneで孤児.metaが生じない構成です。元のモデル・GUID・内容は変更していません。
Unityの既存Scene/PrefabにこのFBX自体へのGUID参照は見つからず、Demo2起動には不要です。
Osaka_Land/textures/wood2.jpgなど必要なテクスチャは通常のプロジェクト側に残します。

復元（Windows / Mac、Python 3.9以降・標準ライブラリのみ）
1. Unityを閉じます。
2. https://github.com/Reo-maru/The-Door-of-Memory/releases から
   MemoryDoor_LargeSources.tar.gz.part0001 ～ part0004 の全4個を
   同じフォルダへダウンロードします。名前は変更しないでください。
   今回の合計は約5.7GBです。Git側のlarge_sources_manifest.jsonと同じ版を使います。
3. プロジェクトのルートフォルダで実行します。

   Windows:
   py -3 Tools\RepositoryTransfer\restore_large_sources.py --parts "C:\Download\LargeSources"

   Mac:
   python3 Tools/RepositoryTransfer/restore_large_sources.py --parts "/path/to/LargeSources"

指定した分割片のSHA-256を検査し、一時フォルダで元ファイルを検証してから配置します。
既存ファイルが同一なら変更しません。別の内容がある場合は上書きせずに停止します。
同名の.metaが既にある場合も、チェックサムが一致すればそのまま使います。
ダウンロードした分割片とは別に、復元用として約6.6GBの空き容量が必要です。
Windowsの保存先はNTFS等の大容量対応形式を使います。
分割片だけを検証し、Assetsへ復元しない場合は --verify-only を追加してください。

梱包（管理者・今後更新するときのみ）
   python3 Tools/RepositoryTransfer/pack_large_sources.py --output Outputs/NewLargeSources

既存出力を上書きしません。既定では1分割片が1,500,000,000バイト以下です。
出力の large_sources_manifest.json を Tools/RepositoryTransfer/ にコピーしてコミットし、
同じmanifestと全partファイルを対応するGitHub Releaseへアップロードしてください。
梱包中に元データが変更された場合は、manifestを完成させずにエラーで停止します。
元のFBXや.metaへは書き込みません。

テスト:
   python3 -m unittest discover -s Tools/RepositoryTransfer -p "test_*.py" -v

GitHubの制限についての公式資料:
https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases
https://docs.github.com/en/repositories/working-with-files/managing-large-files/about-git-large-file-storage
