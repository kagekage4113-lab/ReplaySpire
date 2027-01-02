# ReplaySpire

**Record your Slay the Spire 2 fights, then replay and practice them from any floor and any turn.**

> Mod ID and folder name: **SpireReplay** (unchanged, so updates simply replace the old version).
> Built for Slay the Spire 2 v0.115.0. Solo runs only.

[日本語の説明は下にあります / Japanese below](#日本語)

## What it does

- **Auto-recording:** just play. The start of every solo combat is saved (deck, relics, potions, HP, RNG state).
- **Replay practice:** open "Replay practice" on the main menu, pick a run, pick a floor on the HP graph or the map, pick a turn, and start.
  - **Same order** (same draws, same enemy moves) or **reshuffled** (different RNG, starts from turn 1).
  - Start from a middle turn; the mod fast-forwards to the start of that turn.
  - When the fight ends you can keep going to the reward screen and the map (experimental).
- **Combat log:** read any recorded fight turn by turn (damage, block, buffs, enemy actions).
- **Retry menu:** restart from the same turn, or from turn 1 (same order or reshuffled).
- Recordings can be exported and imported to share them.

## Works with ReviewSpire

[ReviewSpire](https://github.com/kagekage4113-lab/ReviewSpire) reviews each finished run with an AI. With both installed, you can jump from a reviewed turn straight into practice. With ReviewSpire 1.3.0 or later you can also **watch the AI play the fight, or play back your own recorded moves**, and move between turns inside the practice window. With 1.4.0 or later you can **compare your fight with the AI turn by turn**. Its `AllInOne` download already contains this mod, so do not install both copies.

ReplaySpire also works on its own. ReviewSpire is not required.

## Install

**Steam Workshop (easiest):** subscribe to *Spire Replay* (link: see the Releases page / the Workshop page once approved).

**Manual (from this repository):**
1. Download `ReplaySpire-v1.2.0.zip` from the [Releases](../../releases) page and check its SHA256 (shown in the release notes).
2. Unzip it. You get a folder named `SpireReplay`.
3. Put that whole folder into the `mods` folder next to the game executable, for example
   `C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2\mods\SpireReplay`
   (create `mods` if it does not exist).
4. Start the game and enable the mod.
5. To remove it, delete the `SpireReplay` folder.

**Do not install both the Workshop version and the manual version at the same time.** The mod would be loaded twice.

## Your save data

- **Your real saves are not touched.** Practice runs in a separate game window that uses a throw-away temporary save. Your real saves, collection, achievements, stats and run history are not written to.
- The temporary practice save starts with everything unlocked (epochs, compendium, etc.; since 1.0.2). The cards that can appear in combat still follow the unlocks you had when the fight was recorded.
- Recordings are stored in `%APPDATA%\SlayTheSpire2\spire_practice\library` (one `.stspuzzle` file per fight). The mod's own data lives only inside the `spire_practice` folder. Delete it to remove the recordings and nothing else.
- The mod uses game internals that are not officially supported, so please back up `%APPDATA%\SlayTheSpire2` first. Use at your own risk.

## What the mod does on your PC (transparency)

Because mods are code, here is exactly what this one does, so you can check it against the source in `src/`:

- **No internet access.** The mod does not contact any server.
- **One local-only listener.** It opens a TCP listener on `127.0.0.1:47213` (loopback only, not reachable from other computers). It exists only for the optional browser-based run viewer: the viewer can ask the game to start a practice session. It refuses requests whose `Host` is not `127.0.0.1`/`localhost`, and it can only open recording files inside the `spire_practice\library` folder. See `src/Bridge.cs`.
- **It starts a second copy of the game.** Practice mode launches the game executable itself as a child process (with environment variables telling it which recording to load). See `src/Practice.cs`.
- **Files it writes:** only under `user://spire_practice/` (recordings in `library`, a throw-away save in `volatile`). It deletes only recording files in that library folder, when you delete a recording in the mod's screen.
- It patches the game with Harmony (as most mods do) to record fights and to run practice sessions.

## Build from source

Requirements: Windows, the .NET SDK (the script uses its bundled Roslyn compiler), and a Slay the Spire 2 installation.

```powershell
powershell -ExecutionPolicy Bypass -File .\Build-Pack.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2"
```

(or set the `STS2_DIR` environment variable). The result is `pack\mods\SpireReplay`. `ビルド.bat` is a double-click wrapper that passes its arguments through.

## License

MIT, see [LICENSE](LICENSE).

---

## 日本語

**Slay the Spire 2 のソロ戦闘を自動で記録し、あとから「この階の、このターンから」やり直せるMODです。**

> MOD ID とフォルダの名前は **SpireReplay** のままです（前の版にそのまま上書きできます）。
> Slay the Spire 2 v0.115.0 向け。ソロプレイのみ。

### できること
- **自動記録：** 普通に遊ぶだけで、戦闘の開始時点が保存されます（デッキ・レリック・ポーション・HP・乱数など）。
- **リプレイ練習：** メインメニューの「リプレイ練習」→ ラン → HPグラフ／マップで階を選ぶ → ターンを指定して開始。
  - 同じ並び（引きも敵の動きも記録と同じ） / シャッフル（乱数を変えて、1ターン目から）
  - 途中のターンから開始（そのターンの最初の状態まで高速で進みます）
  - 戦闘が終わったら、そのまま報酬・マップへ進めます（実験的）
- **戦闘ログ：** 記録した戦闘を、ターンごとのログで読めます。
- **やり直しメニュー：** 同じターンから／1ターン目から（同じ並び・シャッフル）。
- 記録ファイルは共有（エクスポート／インポート）できます。

### ReviewSpire（ふり返りMOD）と一緒に使う

[ReviewSpire](https://github.com/kagekage4113-lab/ReviewSpire) は、終わったランをAIでふり返るMODです。両方入れると、ふり返りで見ているターンから、そのまま練習を始められます。ReviewSpire 1.3.0 以降なら、練習の窓で、**AIがその戦闘を打つ所や、自分の打った手を流して見る**ことも、ターンを行き来することもできます。1.4.0 以降なら、**自分の記録とAIをターンごとに比べられます**。ReviewSpire のオールインワン版には、このMODがもう入っています（2重に入れないでください）。

このMODだけでも、今まで通り使えます（ReviewSpire は無くても動きます）。

### インストール
**Steam ワークショップ（いちばん簡単）：** 承認後、ワークショップで購読するだけです。

**手動（このリポジトリから）：**
1. [Releases](../../releases) から `ReplaySpire-v1.2.0.zip` をダウンロードし、リリースの説明にある SHA256 と一致するか確認します。
2. 解凍すると `SpireReplay` フォルダができます。
3. そのフォルダごと、ゲームの実行ファイルと同じ場所の `mods` フォルダに入れます。例：
   `C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2\mods\SpireReplay`（`mods` が無ければ作ります）。
4. ゲームを起動して、MODを有効にします。
5. 削除するときは `SpireReplay` フォルダを消すだけです。

**ワークショップ版と手動版を、同時に入れないでください。** MODが2回読み込まれます。

### セーブデータについて
- **本番のセーブには触れません。** 練習は別のゲームウィンドウで、使い捨ての一時セーブを使って動きます。本番のセーブ・コレクション・実績・戦績・ランの履歴には書き込みません。
- 練習の一時セーブは、断章・図鑑などが最初から全部解放されています（1.0.2 から）。戦闘中に出るカードなどの範囲は、記録した時の解放状態のままです。
- 記録は `%APPDATA%\SlayTheSpire2\spire_practice\library` に保存します（戦闘ごとに1つの `.stspuzzle`）。MODの保存データは `spire_practice` フォルダの中だけです。消せば記録だけが消え、ほかには影響しません。
- 公式に想定されていないゲーム内部の機能を使っているため、念のため `%APPDATA%\SlayTheSpire2` のバックアップをおすすめします。本MODの利用による不具合・データ消失について、作者は責任を負いません。

### このMODがPCの上でやること（ソースで確認できます）
- **インターネットには接続しません。** どのサーバーにも通信しません。
- **自分のPCの中だけの待ち受けが1つあります。** `127.0.0.1:47213`（ループバック。ほかのPCからは届きません）で待ち受けます。ブラウザ版のビューアから「この階のこのターンから練習」を頼むためのものです。`Host` が `127.0.0.1`／`localhost` 以外の頼みは断り、開けるのは `spire_practice\library` の中の記録ファイルだけです（`src/Bridge.cs`）。
- **練習のときは、ゲームをもう1つ起動します。** ゲーム本体の実行ファイルを子プロセスとして起動します（`src/Practice.cs`）。
- **書き込む場所：** `user://spire_practice/` の中だけです（`library` に記録、`volatile` に使い捨てのセーブ）。削除するのは、MODの画面で記録を削除したときの、そのフォルダ内の記録ファイルだけです。
- ほかのMODと同じく、Harmony でゲームにパッチを当てて、戦闘の記録と練習の実行をしています。

### ビルド方法
Windows、.NET SDK（同梱のRoslynコンパイラを使います）、Slay the Spire 2 の本体が必要です。

```powershell
powershell -ExecutionPolicy Bypass -File .\Build-Pack.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2"
```

（環境変数 `STS2_DIR` でも指定できます）。結果は `pack\mods\SpireReplay` にできます。`ビルド.bat` は、ダブルクリック用です。

### ライセンス
MIT（[LICENSE](LICENSE) を参照）
