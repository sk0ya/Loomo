# Loomo

**エディタ・ターミナル・ブラウザ・Git を 1 つのウィンドウに並べて使う、Windows 専用の作業場。**
AI に頼む作業は、Loomo のターミナルで動かす [Claude Code](https://claude.com/claude-code) が受け持つ。Loomo はその横で、人が読む・確かめる・直すための場所になる。

![エクスプローラ・エディタ・ブラウザ・ターミナルを並べ、右端にほかの画面の縮小表示が並ぶ「分割」の画面](docs/images/split-layout.png)

## できること

- **画面を並べる** ── ターミナル／エディタ／ブラウザ／Git／差分／検索などの画面（ペイン）を、ドラッグで並べ替え・分割・大きさ変更できる。「分割」と「ドック」の 2 つの並べ方を切り替えられ、どの画面も別ウィンドウへ切り離せる。
- **閉じても元どおり** ── ワークスペース（開いているフォルダーの組）ごとに、タブ・配置・カーソル位置・スクロール位置まで覚えて復元する。ターミナルは Loomo を閉じてもシェルが残り、開き直すと同じセッションに戻る。
- **Claude Code と組み合わせる** ── ターミナルで起動した Claude Code は、VS Code 拡張と同じ方法で Loomo につながる。選んでいる行やエラーが Claude に伝わり、Claude の提案は差分の画面で受け入れるか断るかを選べる。作業中か入力待ちかはタブの印で分かる。
- **Claude に見せてもらう** ── コマンドパレットから登録すると、Claude がファイル・URL・差分を Loomo の画面に出せる。頼めば、小さな HTML の道具（Viewer）を Loomo を作り直さずに書いて出してくれる。
- **どこを見ていたか** ── 画面下の軌跡バーに、開いたファイルや移った場所が時刻つきで残る。少し前に見ていた場所へ戻れる。

主な操作はコマンドパレット（**Ctrl+Shift+P**）から探せる。キーの一覧は左下の ⌨ から開く。

## 動かす

前提: Windows 10/11、[.NET 10 SDK](https://dotnet.microsoft.com/)、WebView2 ランタイム（Windows 11 には入っている）。

```powershell
dotnet build sk0ya.Loomo.sln
dotnet run --project src/Loomo.App/Loomo.App.csproj
dotnet test
```

通常のビルドと publish には AI 用の [理解コスト検出器](tools/Understandability/README.md) が含まれる。
Claude Code 連携とフックが有効なら、Terminal ペインで新しく始めた会話に実行場所と使い方が届く。

Claude Code と組み合わせるときは、Loomo のターミナルで `claude` を起動するだけでつながる。Claude が Loomo に画面を出せるようにするには、コマンドパレットで「Loomo の道具（MCP）を Claude Code に登録するコマンドをコピー」を選び、コピーされたコマンドを PowerShell で 1 回実行する。

## もっと詳しく

- 設計の正本: [`docs/設計/`](docs/設計/README.md)（日本語）
- 開発ガイド: [`AGENTS.md`](AGENTS.md)

> 名前の由来 = **Loom**（織機＝複数の道具を一枚に織り上げる）× **Room**（作業する部屋）。
