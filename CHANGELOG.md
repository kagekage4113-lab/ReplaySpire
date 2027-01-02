# Changelog / 変更の記録

## 1.2.0 (2027-01-02)
- Retry (same order or shuffled) now starts again in the same window. It no longer closes and reopens the game.
- 練習の「再挑戦」（同じ並び・シャッフル）が、窓を閉じずにその場で始まるようになりました。
- The window after a fight has separate buttons for "Retry (same order)" and "Retry (shuffled)".
- 戦闘が終わった後の窓で、「同じ並びで再挑戦」と「シャッフルして再挑戦」を分けました。
- Your original recording is always kept: playing something else, or letting the AI play, no longer replaces it in "Watch replay".
- 元の記録がいつでも残るようにしました。違う手を打ったりAIに打たせたりしても、「記録の観戦」の中身は変わりません。
- With [ReviewSpire](https://github.com/kagekage4113-lab/ReviewSpire) 1.4.0 or later: compare your recording with the AI turn by turn.
- [ReviewSpire](https://github.com/kagekage4113-lab/ReviewSpire) 1.4.0 以降と一緒に入れると、自分の記録とAIをターンごとに比べられます。

## 1.1.0 (2027-01-02)
- New, together with [ReviewSpire](https://github.com/kagekage4113-lab/ReviewSpire) 1.3.0 or later: in the practice window you can watch your recorded moves play back, watch the AI play, and go to another turn without opening a new window.
- [ReviewSpire](https://github.com/kagekage4113-lab/ReviewSpire) 1.3.0 以降と一緒に入れると、練習の窓で、記録した手を流して見る・AIが打つのを見る・ほかのターンへ移る、ができるようになりました。
- The Replay Viewer has a button that goes back to the Run Review (only with ReviewSpire installed).
- リプレイビューアの右上に「レビュービューア」を付けました（ReviewSpire も入っている時だけ）。

## 1.0.5 (2026-12-31)
- Fixed: with thousands of recordings, the game froze for up to a minute when you opened the Replay Viewer. Recordings are now read in the background, and only new ones are read the next time.
- 記録が何千もあると、リプレイビューアを開いた時にゲームが1分ほど固まることがあったのを直しました。裏で読むようにして、次からは新しい記録だけを読みます。

## 1.0.4 (2026-12-30)
- The Replay Viewer now fills the whole game screen. Press Esc or Close (now at the top right) to leave it.
- リプレイビューアを、画面いっぱいに出すようにしました。Esc か、右上に移した「閉じる」で戻ります。
- Fixed: on some PCs, such as ones with a vertical monitor or a small screen, the viewer was cut to part of the screen.
- 縦置きのモニターや小さい画面などで、ビューアが画面の一部にしか出ないことがあるのを直しました。

## 1.0.3 (2026-12-30)
- Practice: the main menu music no longer keeps playing over the fight. You now hear the music of the act or the boss.
- 練習の画面で、ロビーのBGMがずっと重なって流れていたのを直しました。その層やボスの曲だけが流れます。
- Practice: the pause menu now has the Compendium (card library, relics, potion lab, bestiary).
- 練習の一時停止に「コレクション」を出すようにしました（カードライブラリ・レリック・ポーションラボ・敵の図鑑が開けます）。

## 1.0.2 (2026-12-28)
- Now shown as **ReplaySpire** (it was "Spire Replay"). The mod ID and folder name stay `SpireReplay`.
- 表示名を **ReplaySpire** にそろえました。MOD ID とフォルダの名前は `SpireReplay` のままです。
- Practice: the temporary save now starts with everything unlocked. Epochs and the compendium used to be empty. Your real save is still not touched.
- 練習の一時セーブを、最初から全部解放された状態にしました（断章・図鑑が0になっていました）。本番のセーブには、これまで通り触れません。

## 1.0.1 (2026-12-11)
- Fixed an error in the Replay Viewer when the game had already released an icon it was using.
- リプレイビューアで、ゲームが片づけた画像を使おうとしてエラーになる不具合を直しました。

## 1.0.0 (2026-12-07)
- First release. / 最初の公開版。
