# ReplaySpire（リプレイスパイア）

Slay the Spire 2 のソロ戦闘を自動で記録し、あとから「この階の、このターンから」やり直せるMODです。
A mod for Slay the Spire 2 that records your solo combats and lets you replay them from any floor and turn.

## セーブデータについて / Your save data
- **本番のセーブには触れません。** 練習は別のゲームウィンドウで、使い捨ての一時セーブを使って動きます。本番のセーブ・コレクション・実績・戦績・ランの履歴には書き込みません。
- 練習の一時セーブは、断章・図鑑などが最初から全部解放されています（1.0.2 から）。戦闘中に出るカードなどの範囲は、記録した時の解放状態のままです。
- **記録は専用のフォルダに分けて保存します**: `%APPDATA%\SlayTheSpire2\spire_practice\library`（戦闘ごとに1つの `.stspuzzle`）。MODの保存データは `spire_practice` フォルダの中だけです。消せば記録だけが消え、ほかには影響しません。
- 公式に想定されていないゲーム内部の機能を使っているため、念のため `%APPDATA%\SlayTheSpire2` のバックアップをおすすめします。本MODの利用による不具合・データ消失について、作者は責任を負いません。

- **Your real saves are not touched.** Practice runs in a separate game window with a throw-away temporary save. Your real saves, collection, achievements, stats and run history are not written to.
- The temporary practice save starts with everything unlocked (epochs, compendium, etc.; since 1.0.2). The cards that can appear in combat still follow the unlocks you had when the fight was recorded.
- **Recordings are stored separately** in `%APPDATA%\SlayTheSpire2\spire_practice\library` (one `.stspuzzle` per combat). The mod's own data lives only inside the `spire_practice` folder; delete it to remove the recordings and nothing else.
- The mod uses game internals that are not officially supported, so please back up `%APPDATA%\SlayTheSpire2` first. Use at your own risk.

## できること / Features
- **自動記録**: 普通に遊ぶだけで、戦闘の開始時点が自動で保存されます（デッキ・レリック・ポーション・HP・乱数など）。他人のデータは入っていません。
- **リプレイ練習**: メインメニュー右上の「リプレイ練習」から、ラン → HPグラフ／マップで階を選ぶ → ターンを指定して開始。
  - 同じ並び（引きも敵の動きも記録と同じ） / シャッフル（乱数を変えて）
  - 途中のターンから開始（そのターンの最初の状態まで高速で進みます）
  - 戦闘が終わったら、そのまま報酬・マップへ進めます（実験的。敵や報酬は元のランと変わることがあります）
- **戦闘ログ**: 記録した戦闘を、ターンごとのログで読めます（ダメージ・ブロック・バフ・敵の行動など）。
- 高速モードなどのオプションは、ふだんの設定を引き継ぎます。

## 使い方 / Install
1. 配布物の `SpireReplay` フォルダを、ゲームの `mods` フォルダに入れます（Steam ワークショップなら購読するだけ）。
2. ゲームを起動し、MODを有効にします。戦闘を遊ぶと記録がたまります。

記録の保存先 / Data: `%APPDATA%\SlayTheSpire2\spire_practice\library`（`.stspuzzle`）

## 制限 / Notes
- ソロプレイのみ。記録はゲームのバージョンが同じでないと開けません（アップデート後は古い記録が使えなくなることがあります）。
- 練習はゲームをもう1つ起動します（本番のセーブとコレクションに影響を与えないため）。
- 記録ファイルは共有（エクスポート／インポート）できます。

## ライセンス / License
MIT（`LICENSE` を参照）
