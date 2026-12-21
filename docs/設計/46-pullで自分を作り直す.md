# §46 pull で自分を作り直す（2026-12-21）

> 状態: **実装済み**。実装は `src/Loomo.App.Logic/Services/Startup/SelfUpdate.cs`（判断 `SelfUpdatePolicy`・置き場所 `SelfUpdateLayout`・
> 見張りと作り直し `SelfUpdateFeature`）、入れ替えの口は既存の `StableInstall`（置き場から起きて写す）と乗り換え（§34.6 の handoff）。
> テスト: `SelfUpdatePolicyTests`。

## §46.1 目的

Loomo は自分のリポジトリを `git pull` しても、ビルドして exe を入れ替えるまで古いままだった。別の PC で使うたびに
「pull → 開いている Loomo を閉じる → ビルド → 開き直す」を手でやる。閉じればターミナルのシェル（中の Claude Code ごと）が終わる。
ブラウザの自動更新のように、**pull は Loomo の外で人がやり、気づいて作って入れ替えるのは Loomo 自身**にする。

## §46.2 決めたこと（人と合意）

- **きっかけは外から入った変化だけ**：reflog（`.git/logs/HEAD`）の行が `pull…` か `merge…` で始まるもの。手元のコミット・
  チェックアウト・リセットでは作らない——このリポジトリでは Claude がしょっちゅうコミットしており、そのたびに裏でビルドを
  走らせない（手元の変更を普段使いへ入れるのは `publish-stable`・§AGENTS.md）。
- **入れ替えは手が空いたとき自動で**：新しい版ができたら、システム全体で 5 分入力が無く（`LastUserInput`）、部屋に止める理由が
  無いとき（`ShellWindow.StableSwitchBlocker`：Claude Code が作業中・承認待ち／切り離した窓にターミナルがある／ほかの窓
  （ダイアログ・設定）が開いている）に乗り換える。通知の「今すぐ入れ替える」でも入れ替えられる。
- **動いている置き場所ごとに形を決める**（`SelfUpdatePolicy.KindOf`）。
  - **リポジトリの `src\Loomo.App\bin\Debug`**（別の PC の使い方）：4 つ上が `.git` とソリューションのあるリポジトリ。
    作り直し用のフォルダーは `%LOCALAPPDATA%\Loomo\self-update\<リポジトリのパスのハッシュ 8 桁>\`。
  - **普段使いの安定版 `%LOCALAPPDATA%\Loomo\stable\app`**：元のリポジトリは版の `build-source.json`（`Publish-LoomoStable.ps1` が書く）。
    作り直し用のフォルダーは `stable\` そのもの（置き場 `stable\next` を共有）。
  - それ以外（Release の出力・発行した単体の exe・テスト）では何もしない。
- 設定「Loomo：ソースを pull したら作り直して入れ替える」（`SelfUpdateFromSource`、既定 ON）で止められる。

## §46.3 流れ

1. **見張る**：元のリポジトリの `.git\logs\HEAD` 1 ファイルだけ（`SingleFileWatcher`・デバウンス 2 秒）。再帰監視はしない（§24.8）。
   起動時にも 1 回見る（閉じている間に pull されたぶん）。作り直し用のワークツリーの HEAD は `.git\worktrees\…\logs\HEAD` に
   書かれるので、自分の作業で見張りが発火し続けることはない。
2. **いまの版より後の pull か**（`SelfUpdatePolicy.CommitToBuild`）：版の元のコミット（`build-source.json`）が reflog にあればその行より後、
   無ければ**版を作った時刻**（Loomo の dll のうち最も新しい書き込み）より後の行を見る。手で `dotnet build` した `bin\Debug` は元の
   コミットを書き残さず、残っていても dll より古い `build-source.json` は使わない（あとで手でビルドした）。作った・作れなかった
   コミットは作り直さない（作れなかったものは `update-failed.txt` に残し、再起動のたびに作り直さない）。
3. **作る**（専用スレッド・子プロセスは BelowNormal・ログは作り直し用のフォルダーの `update.log`）：
   - 作り直し用のワークツリー（`<作り直し用>\src`、元のリポジトリの `git worktree add --detach`）をそのコミットへ合わせる。
     人の作業ツリー（書きかけの変更）にも、動いている版のフォルダー（ロックされている）にも触らないため。
     壊れていれば消して `worktree prune` から作り直す。Git ペインのワークツリー一覧にはこれが 1 つ見える。
   - `bin\Debug`：`dotnet build src\Loomo.App\Loomo.App.csproj -c Debug`（出力は空から）→ 置き場 `<作り直し用>\next` へ `/MIR` で写し、
     `build-source.json` と、写し先（`bin\Debug`）を書いた目印 `install-to.txt` を置く。
   - 安定版：そのコミットの `tools\dev\Publish-LoomoStable.ps1 -NoShortcut`（pwsh が無ければ Windows PowerShell）。
4. **入れ替える**：乗り換え（§34.6）で置き場の exe を起こす。置き場から起きた版は前の Loomo が終わるのを待って
   `StableInstall` で写し先へ写し（写したら目印を下ろす）、写し先から起こし直す。シェルは常駐ホストに残り、新しい版が同じタブ ID で
   繋ぎ直す。データの置き場所の指定（`LOOMO_DATA_DIR`）は写したあとの起動にも渡し直す。
5. **入れ替える前に閉じた**：次の起動の最初に置き場の目印を見て、置き場の版を起こしてそのまま終わる（`SelfUpdateLayout.TryStartPendingVersion`）。
   同じフォルダーの Loomo がほかに動いている（ファイルを開くために起こされた二つ目）ときはしない。

## §46.4 既知の限界

- 元のリポジトリの `.git` がフォルダーであることが前提（リポジトリ自体がワークツリーで `.git` がファイルなら見張れない）。
- `bin\Debug` への写しは `/MIR`：`bin\Debug` にだけあるファイルは消える（出力以外のものを置かない前提）。
- 作り直しの最中に手で `dotnet build` すると、置き場の版と `bin\Debug` が食い違うことがある（次の入れ替えで置き場の版に揃う）。
