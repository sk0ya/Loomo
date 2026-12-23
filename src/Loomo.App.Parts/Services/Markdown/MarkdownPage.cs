using System;
using System.Text;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.App.Services;

/// <summary>Markdown プレビューのフル HTML 文書の組み立て（テーマ別 CSS とスクロール同期／mermaid の JS を含む）。
/// Markdown 本体のパースは <see cref="MarkdownRenderer"/>。</summary>
internal static class MarkdownPage
{
    internal static string BuildPage(
        string body, string? title, string styleName, string? baseHref = null,
        PreviewMode mode = PreviewMode.Document, string? marpMarkdown = null, bool presentation = false,
        bool outline = false)
    {
        var t = title != null ? MarkdownRenderer.Encode(title) : "Preview";
        var css = PreviewCss(styleName);
        var baseTag = string.IsNullOrEmpty(baseHref) ? "" : $"<base href=\"{MarkdownRenderer.EncodeAttribute(baseHref)}\">";
        var mermaidTheme = UserThemes.TryGet(CustomThemeKind.Preview, NormalizeStyle(styleName)) is { } user ? (user.IsLight ? "default" : "dark")
            : NormalizeStyle(styleName) is "Light" or "GitHub" or "SolarizedLight" or "CatppuccinLatte"
            or "RosePineDawn" or "GruvboxLight" or "OneLight"
            or "TokyoNightDay" or "EverforestLight" or "AyuLight" or "KanagawaLotus" or "Dayfox" or "IcebergLight" or "FlexokiLight" or "ModusOperandi" or "Tomorrow" or "NightOwlLight" or "PaperColorLight"
            ? "default" : "dark";

        // 描画モード（ページ側 JS が読む）。marp は本文を空のステージにし、生 Markdown を JS へ渡す。
        var modeJs = mode == PreviewMode.Marp ? "marp" : "document";
        // presentation=発表（1枚ずつ・キー送り）／既定は縦並びで全スライド表示（スクロール）。
        var presentationJs = presentation ? "true" : "false";
        // アウトライン（見出し一覧）を出すか。実際の組み立ては本文の見出しからページ側 JS が行う
        // （本文差し替えのたびに組み直せる＝C# が同じ一覧を二重に埋め込まなくてよい）。
        var outlineJs = outline ? "true" : "false";
        var bodyClass = presentation ? " class=\"loomo-present\""
                      : mode == PreviewMode.Marp ? " class=\"loomo-vertical\""
                      : "";
        var pageBody = mode == PreviewMode.Marp ? "<div id=\"marp-root\"></div>" : body;
        // 生 Markdown は <script> 内 JS 文字列として埋め込む。既定エンコーダが <,>,& を \uXXXX 化するので
        // </script> でタグが閉じる事故が起きない。
        var marpBootstrap = mode == PreviewMode.Marp && marpMarkdown is not null
            ? $"<script>window.__marpSrc = {System.Text.Json.JsonSerializer.Serialize(marpMarkdown)};</script>"
            : "";

        return $$"""
            <!DOCTYPE html>
            <html>
            <head>
            <meta charset="utf-8">
            {{baseTag}}
            <title>{{t}}</title>
            <style>
            {{css}}
            </style>
            <script>
            (() => {
                let suppressScrollMessage = false;
                let pendingApply = null;  // host(editor)→preview の最新要求（未適用）: ratio / line / tail
                let applyScheduled = false;
                let reportScheduled = false;
                let resizeScheduled = false;
                // 最後に意図したスクロール位置（resize 時の貼り直し基準）。line はソース行（小数）。
                let lastPos = { ratio: 0, line: null, tail: 0 };
                let sourceLineCount = 0;  // エディタのバッファ行数（最後の目印より後ろの補間に使う）
                let markdownEditMode = false;
                let markdownSource = '';
                let latestBodyHtml = null;
                let richEditTimer = null;

                const mermaidTheme = '{{mermaidTheme}}';
                const mermaidSrc = 'https://{{MarkdownRenderer.AssetsVirtualHost}}/mermaid.min.js';
                let mermaidRequested = false;

                // 描画モード（C# が決めてページに焼き込む）。marp はスライド、document は従来表示。
                const previewMode = '{{modeJs}}';
                // presentation=発表（1枚ずつ・キー送り）。false＝縦並びで全スライド表示（スクロール）が既定。
                const presentation = {{presentationJs}};
                const isMarp = previewMode === 'marp';
                const marpSrc = 'https://{{MarkdownRenderer.AssetsVirtualHost}}/marp.min.js';

                let slides = [];
                let slideIndex = 0;
                let indicatorEl = null;

                // marp-core（3.6MB）はスライドが marp のときだけ遅延ロードする。
                let marpLoading = false, marpReady = false, pendingMarp = null, marpInstance = null;
                function ensureMarp(cb) {
                    if (marpReady) { cb(); return; }
                    pendingMarp = cb;
                    if (marpLoading) return;
                    marpLoading = true;
                    const s = document.createElement('script');
                    s.src = marpSrc;
                    s.onload = () => { marpReady = true; const c = pendingMarp; pendingMarp = null; if (c) c(); };
                    s.onerror = () => { marpLoading = false; };
                    document.head.appendChild(s);
                }

                function renderMarp(markdown) {
                    ensureMarp(() => {
                        try {
                            marpInstance = marpInstance || new window.Marp({ inlineSVG: false, html: true });
                            const out = marpInstance.render(markdown);
                            let style = document.getElementById('marp-style');
                            if (!style) { style = document.createElement('style'); style.id = 'marp-style'; document.head.appendChild(style); }
                            style.textContent = out.css;
                            const root = document.getElementById('marp-root');
                            if (!root) return;
                            root.innerHTML = out.html;
                            layoutAfterBuild(root);
                        } catch (e) {}
                    });
                }

                function collectSlides(scope) {
                    slides = Array.prototype.slice.call((scope || document).querySelectorAll('section'));
                    if (slideIndex >= slides.length) slideIndex = Math.max(0, slides.length - 1);
                }

                // スライド群を組み立てた後の配置。発表＝1枚ずつ、既定＝縦並び全表示。
                function layoutAfterBuild(scope) {
                    collectSlides(scope);
                    if (presentation) showSlide(slideIndex);
                    else layoutVertical();
                    renderMermaid();
                }

                // 縦並び（既定）：全スライドを表示したまま、横幅に合わせて zoom で縮小する（高さも追従＝積み重ね）。
                function verticalZoomTarget() {
                    return document.querySelector('#marp-root .marpit');
                }
                function applyVerticalZoom() {
                    const c = verticalZoomTarget();
                    if (!c) return;
                    c.style.zoom = Math.min(1, window.innerWidth / 1312);   // 1280 + 余白
                }
                function layoutVertical() {
                    for (let k = 0; k < slides.length; k++) {
                        const s = slides[k];
                        s.style.display = '';
                        s.style.position = '';
                        s.style.left = s.style.top = s.style.transform = '';
                    }
                    applyVerticalZoom();
                }

                // 発表（1枚ずつ）：固定サイズのスライドを画面中央へ拡大表示する。
                function layoutSlide() {
                    const s = slides[slideIndex];
                    if (!s) return;
                    const sw = s.offsetWidth || 1280, sh = s.offsetHeight || 720;
                    const scale = Math.min(window.innerWidth / sw, window.innerHeight / sh);
                    s.style.position = 'absolute';
                    s.style.left = '50%';
                    s.style.top = '50%';
                    s.style.margin = '0';
                    s.style.transformOrigin = 'center center';
                    s.style.transform = 'translate(-50%, -50%) scale(' + scale + ')';
                }

                function showSlide(i) {
                    if (!slides.length) { updateIndicator(); return; }
                    slideIndex = Math.min(Math.max(0, i), slides.length - 1);
                    for (let k = 0; k < slides.length; k++)
                        slides[k].style.display = k === slideIndex ? 'block' : 'none';
                    layoutSlide();
                    updateIndicator();
                }

                function updateIndicator() {
                    if (!presentation) return;
                    if (!indicatorEl) {
                        indicatorEl = document.createElement('div');
                        indicatorEl.className = 'loomo-slide-indicator';
                        document.body.appendChild(indicatorEl);
                    }
                    indicatorEl.textContent = slides.length ? (slideIndex + 1) + ' / ' + slides.length : '';
                    indicatorEl.style.display = slides.length ? 'block' : 'none';
                }

                function scrollMax() {
                    const doc = document.documentElement;
                    return Math.max(0, doc.scrollHeight - window.innerHeight);
                }

                function scrollRatio() {
                    const max = scrollMax();
                    return max <= 0 ? 0 : window.scrollY / max;
                }

                // --- ソース行で合わせるスクロール同期 ---
                // 比率で合わせると、画像・図・表・長いコードのように描画の高さがソース行数と比例しない
                // 箇所でエディタと見えている場所がずれていく。本文直下のブロックに C# が刻んだ
                // data-source-line（0始まりのソース行）を目印に、目印の間は線形に補う。
                // 目印の位置は毎フレーム測り直さず控えておく。本文の差し替え・画像の読込・図の描画・
                // 幅の変更はどれも文書の高さか幅かブロック数を変えるので、それを鍵に測り直す。
                let anchorCache = null, anchorKey = '';
                function closedAnchors() {
                    const doc = document.documentElement;
                    const key = doc.scrollHeight + ':' + doc.clientWidth + ':' + document.body.childElementCount + ':' + sourceLineCount;
                    if (key !== anchorKey) { anchorKey = key; anchorCache = measureAnchors(doc.scrollHeight); }
                    return anchorCache;
                }
                // 先頭（0 行目＝ページ上端）と末尾（最後のブロックの data-source-end＝文書の下端）を足して両端を閉じる。
                function measureAnchors(end) {
                    const a = [];
                    const top = window.scrollY;
                    let endLine = 0;
                    for (const el of document.body.children) {
                        const v = el.getAttribute('data-source-line');
                        if (v === null) continue;
                        const e = el.getAttribute('data-source-end');
                        if (e !== null) endLine = Number(e);
                        const r = el.getBoundingClientRect();
                        if (r.height === 0 && r.width === 0) continue;   // 非表示
                        const line = Number(v), y = r.top + top;
                        const last = a[a.length - 1];
                        if (last && (line <= last.line || y < last.y)) continue;   // 単調でない目印は捨てる
                        a.push({ line, y });
                    }
                    if (a.length === 0) return null;
                    if (a[0].line > 0) a.unshift({ line: 0, y: 0 });
                    const lastLine = Math.max(endLine, sourceLineCount, a[a.length - 1].line + 1);
                    if (end > a[a.length - 1].y) a.push({ line: lastLine, y: end });
                    return a;
                }
                function lineToY(line, a) {
                    for (let i = a.length - 1; i >= 0; i--) {
                        if (a[i].line > line) continue;
                        const b = a[i + 1];
                        if (!b) return a[i].y;
                        return a[i].y + (line - a[i].line) / (b.line - a[i].line) * (b.y - a[i].y);
                    }
                    return 0;
                }
                function yToLine(y, a) {
                    for (let i = a.length - 1; i >= 0; i--) {
                        if (a[i].y > y) continue;
                        const b = a[i + 1];
                        if (!b || b.y <= a[i].y) return a[i].line;
                        return a[i].line + (y - a[i].y) / (b.y - a[i].y) * (b.line - a[i].line);
                    }
                    return 0;
                }
                // 末尾の1画面では行の対応から終端へ寄せる（エディタ側 EditorSupportScrollSync.TailBlend と同じ式）。
                function tailBlend(offset, max, viewport) {
                    if (max <= 0 || viewport <= 0) return 0;
                    const remaining = max - offset;
                    return remaining >= viewport ? 0 : Math.min(1, Math.max(0, 1 - remaining / viewport));
                }
                function scrollYFor(pos) {
                    const max = scrollMax();
                    const a = pos.line === null ? null : closedAnchors();
                    if (!a) return max * pos.ratio;
                    const y = Math.min(max, lineToY(pos.line, a));
                    return y + (max - y) * pos.tail;
                }
                function currentPos() {
                    const a = closedAnchors();
                    const ratio = scrollRatio();
                    if (!a) return { ratio, line: null, tail: 0 };
                    return { ratio, line: yToLine(window.scrollY, a), tail: tailBlend(window.scrollY, scrollMax(), window.innerHeight) };
                }

                // 本文に mermaid 図があるときだけ mermaid.min.js を遅延ロードして描画する（図の無い
                // ページはランタイムを読み込まない）。本文差し替え後は data-processed の付かない新しい
                // 図だけが run() で描かれる。読込失敗・構文エラーは原文テキストのまま残る。
                function renderMermaid() {
                    if (!document.querySelector('.mermaid')) return;
                    if (window.mermaid) { try { window.mermaid.run(); } catch (e) {} return; }
                    if (mermaidRequested) return;
                    mermaidRequested = true;
                    const s = document.createElement('script');
                    s.src = mermaidSrc;
                    s.onload = () => {
                        try {
                            window.mermaid.initialize({ startOnLoad: false, theme: mermaidTheme, suppressErrorRendering: true });
                            window.mermaid.run();
                        } catch (e) {}
                    };
                    s.onerror = () => { mermaidRequested = false; };
                    document.head.appendChild(s);
                }

                // --- アウトライン（見出し一覧）：右端に固定表示し、クリックでその見出しへ飛ぶ ---
                // 一覧は<b>本文の見出しから組む</b>。本文差し替え（applyBody）で body.innerHTML ごと
                // 消えるので、描画のたびに組み直す（mermaid と同じ扱い）。見出しが1つも無い文書では
                // 出さない＝幅も空けない（ON のままでも邪魔にならない）。
                const outlineEnabled = {{outlineJs}};
                let outlineEntries = [];   // { a, el } の並び（本文順）
                let outlineScheduled = false;
                // 狭いペインで一覧を開いたままにしているか（帯を押して切り替える）。一覧は本文差し替えのたびに
                // 作り直すので、状態はここに持つ。
                let outlinePinned = false;
                // 畳んだ見出しの鍵（レベル＋文字＋同名の何番目か）。一覧は本文差し替えのたびに作り直すので、
                // 要素ではなく鍵で持つ——打鍵のたびに畳んだ節が開き直ってはいけない。
                const outlineCollapsed = new Set();

                // scrollHint は、パネルが既に消えている呼び出し元（applyBody は body ごと差し替えるので、
                // ここへ来た時点で前のパネルは無い）が控えておいた一覧のスクロール位置。
                function buildOutline(scrollHint) {
                    outlineEntries = [];
                    const previous = document.querySelector('.loomo-outline-panel');
                    // 編集中は本文差し替えのたびにここへ来る。一覧自体のスクロール位置は引き継ぐ
                    // ——引き継がないと、長い文書で一覧を下へ送ってから打鍵するたび先頭へ戻ってしまう。
                    const keptScroll = previous ? previous.scrollTop : (scrollHint || 0);
                    if (previous) previous.remove();
                    // marp（スライド）は見出しがスライドの中身なので一覧にしない。
                    const headings = outlineEnabled && !isMarp
                        ? Array.prototype.slice.call(
                            document.querySelectorAll('h1[id],h2[id],h3[id],h4[id],h5[id],h6[id]'))
                        : [];
                    if (!headings.length) {
                        document.body.classList.remove('loomo-outline');
                        return;
                    }
                    const levels = headings.map(h => Number(h.tagName.slice(1)));
                    const minLevel = Math.min.apply(null, levels);
                    const panel = document.createElement('aside');
                    panel.className = 'loomo-outline-panel';
                    const heading = document.createElement('div');
                    heading.className = 'loomo-outline-title';
                    heading.textContent = 'アウトライン';
                    heading.title = '狭いときは、ここ（畳んだ帯なら上端の ≡）を押すと開いたままにする。もう一度押すと畳む';
                    panel.appendChild(heading);
                    const nav = document.createElement('nav');
                    const seen = new Map();
                    for (let i = 0; i < headings.length; i++) {
                        const h = headings[i];
                        const a = document.createElement('a');
                        a.href = '#' + h.id;                     // クリックは本文リンクと同じ経路で自前スクロール
                        a.className = 'outline-h' + levels[i];
                        a.style.paddingLeft = (4 + (levels[i] - minLevel) * 12) + 'px';
                        // 見出しの中にあるパーマリンク（#）を落とした文字だけを拾う。
                        const clone = h.cloneNode(true);
                        const anchor = clone.querySelector('.heading-anchor');
                        if (anchor) anchor.remove();
                        const text = (clone.textContent || '').trim();
                        a.textContent = text;
                        a.title = text;
                        const baseKey = levels[i] + ':' + text;
                        const nth = (seen.get(baseKey) || 0) + 1;
                        seen.set(baseKey, nth);
                        const key = baseKey + '#' + nth;
                        // 子（直後に続く、より深い見出し）を持つ項目だけ ▸ で畳める。葉は同じ幅を空けて字下げをそろえる。
                        const hasChildren = i + 1 < headings.length && levels[i + 1] > levels[i];
                        const twisty = document.createElement('span');
                        twisty.className = 'loomo-outline-twisty';
                        if (hasChildren) {
                            twisty.textContent = '▸';
                            twisty.title = '畳む／開く';
                            twisty.addEventListener('click', ev => {
                                ev.preventDefault();
                                ev.stopPropagation();   // 見出しへ飛ばない・狭いペインの帯の開閉にも流さない
                                if (outlineCollapsed.has(key)) outlineCollapsed.delete(key);
                                else outlineCollapsed.add(key);
                                applyOutlineCollapse();
                            });
                        }
                        a.insertBefore(twisty, a.firstChild);
                        // 飛び先は href の解決（＝同じ id の<b>最初</b>の要素）ではなく、この項目が指す
                        // 見出し要素そのもの。見出し id は正規化しただけで一意化されていないので、
                        // 同名の見出しが2つある文書（「## まとめ」が複数など）だと href では常に
                        // 1つ目へ飛んでしまい、後ろの節へは一覧から辿れなくなる。
                        a.addEventListener('click', ev => {
                            ev.preventDefault();
                            ev.stopPropagation();   // 本文リンクの振り分け（ホストへ postMessage）へ流さない
                            h.scrollIntoView();
                        });
                        nav.appendChild(a);
                        outlineEntries.push({ a, el: h, level: levels[i], key, hasChildren, hidden: false });
                    }
                    panel.appendChild(nav);
                    // 見出し行の「すべて畳む／すべて開く」。畳めるものが1つも無い（平らな）文書では出さない。
                    if (outlineEntries.some(e => e.hasChildren)) {
                        const all = document.createElement('button');
                        all.className = 'loomo-outline-all';
                        all.addEventListener('click', ev => {
                            ev.stopPropagation();
                            const parents = outlineEntries.filter(e => e.hasChildren);
                            const collapseAll = parents.some(e => !outlineCollapsed.has(e.key));
                            for (const e of parents) {
                                if (collapseAll) outlineCollapsed.add(e.key);
                                else outlineCollapsed.delete(e.key);
                            }
                            applyOutlineCollapse();
                        });
                        heading.appendChild(all);
                    }
                    // 消えた見出しの鍵は捨てる（同名の見出しを後から足したとき、昔の畳み状態が蘇らないように）。
                    const live = new Set(outlineEntries.map(e => e.key));
                    for (const k of Array.from(outlineCollapsed)) if (!live.has(k)) outlineCollapsed.delete(k);
                    applyOutlineCollapse(true);
                    // 狭いペインの帯：押すと開いたまま／もう一度押すと畳む（触れている間だけ開くのでは、目次を見ながら
                    // 本文を読めない）。項目の押下は飛び先へ。
                    panel.addEventListener('click', ev => {
                        if (ev.target.closest && ev.target.closest('a')) return;
                        outlinePinned = !outlinePinned;
                        document.body.classList.toggle('loomo-outline-pinned', outlinePinned);
                    });
                    document.body.appendChild(panel);
                    panel.scrollTop = keptScroll;
                    document.body.classList.add('loomo-outline');
                    updateOutlineActive();
                }

                // 畳んだ見出しの子孫を隠す。祖先のうち畳まれているものを積んでおき、その配下（より深い見出し）を隠す。
                function applyOutlineCollapse(skipActive) {
                    const stack = [];
                    for (const e of outlineEntries) {
                        while (stack.length && stack[stack.length - 1] >= e.level) stack.pop();
                        e.hidden = stack.length > 0;
                        e.a.classList.toggle('collapsed-hidden', e.hidden);
                        const collapsed = e.hasChildren && outlineCollapsed.has(e.key);
                        e.a.classList.toggle('collapsed', collapsed);
                        if (collapsed) stack.push(e.level);
                    }
                    // 組み立て中（まだ文書に挿していない）パネルでも引けるよう、項目から辿る。
                    const panel = outlineEntries.length ? outlineEntries[0].a.closest('.loomo-outline-panel') : null;
                    const all = panel ? panel.querySelector('.loomo-outline-all') : null;
                    if (all) {
                        const anyOpen = outlineEntries.some(e => e.hasChildren && !outlineCollapsed.has(e.key));
                        all.textContent = anyOpen ? '⊟' : '⊞';
                        all.title = anyOpen ? 'すべて畳む' : 'すべて開く';
                    }
                    if (!skipActive) updateOutlineActive();
                }

                // いま画面の上端にある見出しを強調する（本文をスクロールした先が一覧上で分かる）。
                function updateOutlineActive() {
                    if (!outlineEntries.length) return;
                    let active = 0;
                    for (let i = 0; i < outlineEntries.length; i++) {
                        if (outlineEntries[i].el.getBoundingClientRect().top <= 80) active = i;
                        else break;
                    }
                    // 畳んだ節の中に居るときは、見えている祖先（＝畳んだ見出し）を強調する。
                    while (active > 0 && outlineEntries[active].hidden) active--;
                    for (let i = 0; i < outlineEntries.length; i++)
                        outlineEntries[i].a.classList.toggle('active', i === active);
                }

                // 本文ブロックの「元の HTML」。mermaid 描画や contentEditable の付与で DOM は書き換わるので、
                // 差分比較は今の outerHTML ではなく、挿入した時点の HTML（ここに控えた値）で行う。
                const bodySrc = new WeakMap();
                function isPageChrome(n) {
                    return n.nodeType === 1 && (n.classList.contains('loomo-outline-panel')
                        || n.classList.contains('loomo-lightbox') || n.classList.contains('loomo-slide-indicator'));
                }
                // 行の目印（data-source-line / data-source-end）は比較から外す。上で1行足しただけで後ろの
                // 全ブロックの目印がずれるので、含めると毎打鍵ほぼ全体を差し替えてしまう（目印は残した
                // ブロックへ書き写す）。
                function nodeSrc(n) {
                    if (n.nodeType !== 1) return n.nodeType + ':' + n.nodeValue;
                    const h = n.outerHTML, gt = h.indexOf('>');
                    return h.slice(0, gt).replace(/ data-source-(?:line|end)="\d+"/g, '') + h.slice(gt);
                }
                function copySourceLine(from, to) {
                    if (from.nodeType !== 1 || to.nodeType !== 1) return;
                    for (const name of ['data-source-line', 'data-source-end']) {
                        const v = from.getAttribute(name);
                        if (v === null) to.removeAttribute(name);
                        else if (to.getAttribute(name) !== v) to.setAttribute(name, v);
                    }
                }
                function stampBody() {
                    for (const n of document.body.childNodes)
                        if (!isPageChrome(n) && !bodySrc.has(n)) bodySrc.set(n, nodeSrc(n));
                }

                // フル再ナビゲートせず本文だけ差し替える（編集ごとのページ再読込＝チカチカを防ぐ）。
                // body 直下のブロックを前後から突き合わせ、変わった区間だけを入れ替える差分描画。
                // 変わっていないブロック（描画済みの mermaid 図・読込済みの画像を含む）はそのまま残るので、
                // 文書高が崩れず、スクロール位置にも触らない（画面より上の変化はブラウザのスクロール
                // アンカリングが吸収する）。以前は body.innerHTML ごと差し替えて比率で貼り直していたため、
                // 打鍵のたびに表示位置が飛んでいた。
                // full=true は contentEditable 編集の後など、DOM が控えた HTML とずれている場合の全差し替え。
                function applyBody(html, full) {
                    latestBodyHtml = html;
                    if (markdownEditMode) return;
                    suppressScrollMessage = true;
                    // 末尾で書き進めている間は末尾に付いていく（アンカリングは画面より上の変化しか吸収しない）。
                    const wasAtBottom = scrollMax() > 0 && window.scrollY >= scrollMax() - 2;
                    const tpl = document.createElement('template');
                    tpl.innerHTML = html;
                    const next = Array.from(tpl.content.childNodes);
                    const nextSrc = next.map(nodeSrc);
                    const cur = Array.from(document.body.childNodes).filter(n => !isPageChrome(n));
                    const curSrc = cur.map(n => full ? null : (bodySrc.has(n) ? bodySrc.get(n) : nodeSrc(n)));
                    let head = 0;
                    while (head < cur.length && head < next.length && curSrc[head] === nextSrc[head]) head++;
                    let tail = 0;
                    while (tail < cur.length - head && tail < next.length - head
                        && curSrc[cur.length - 1 - tail] === nextSrc[next.length - 1 - tail]) tail++;
                    const changed = head < cur.length - tail || head < next.length - tail;
                    for (let i = 0; i < head; i++) copySourceLine(next[i], cur[i]);
                    for (let i = 1; i <= tail; i++) copySourceLine(next[next.length - i], cur[cur.length - i]);
                    anchorKey = '';   // 行番号だけ変わって高さは同じ、もあるので必ず測り直させる
                    if (changed) {
                        const ref = tail > 0 ? cur[cur.length - tail] : null;
                        for (let i = head; i < cur.length - tail; i++) cur[i].remove();
                        for (let i = head; i < next.length - tail; i++) {
                            bodySrc.set(next[i], nextSrc[i]);
                            document.body.insertBefore(next[i], ref);
                        }
                        renderMermaid();   // data-processed の付かない新しい図だけが描かれる
                        buildOutline();    // 見出しが変わりうるので一覧を組み直す（一覧のスクロール位置は引き継ぐ）
                        if (wasAtBottom) window.scrollTo(0, scrollMax());
                    }
                    requestAnimationFrame(() => requestAnimationFrame(() => { suppressScrollMessage = false; }));
                }

                // 1 フレームに 1 回だけ scrollTo する。連続スクロールで殺到する要求は最新値へ畳む。
                function applyPending() {
                    applyScheduled = false;
                    if (pendingApply === null) return;
                    const pos = pendingApply;
                    pendingApply = null;
                    lastPos = pos;
                    suppressScrollMessage = true;
                    window.scrollTo(0, scrollYFor(pos));
                    // Re-enable only after the resulting 'scroll' event has been dispatched,
                    // so the echo is suppressed regardless of how slow layout/scroll is.
                    requestAnimationFrame(() => requestAnimationFrame(() => { suppressScrollMessage = false; }));
                }

                // line（ソース行・小数）が無い呼び出しは比率だけで合わせる。
                window.setMarkdownPreviewScrollRatio = (ratio, line, lines, tail) => {
                    if (presentation) return;   // 発表中は縦スクロール同期しない（ページ送りで操作）
                    if (Number(lines) > 0) sourceLineCount = Number(lines);
                    pendingApply = {
                        ratio: Math.min(1, Math.max(0, Number(ratio) || 0)),
                        line: typeof line === 'number' && isFinite(line) ? Math.max(0, line) : null,
                        tail: Math.min(1, Math.max(0, Number(tail) || 0))
                    };
                    if (!applyScheduled) {
                        applyScheduled = true;
                        requestAnimationFrame(applyPending);
                    }
                };

                // host(editor)→preview は ExecuteScript ではなく PostWebMessage で届く（コンパイル不要・往復待ちなし）。
                if (window.chrome?.webview) {
                    window.chrome.webview.addEventListener('message', e => {
                        const d = e.data;
                        if (!d) return;
                        if (d.type === 'setScrollRatio') window.setMarkdownPreviewScrollRatio(d.ratio, d.line, d.lines, d.tail);
                        else if (d.type === 'setBody') {
                            latestBodyHtml = d.html;
                            // marp は d.html に生 Markdown が載る。document は本文 HTML を差し替える。
                            if (!markdownEditMode) {
                                if (previewMode === 'marp') renderMarp(d.html);
                                else applyBody(d.html);
                            }
                        } else if (d.type === 'setMarkdownEditMode') {
                            markdownSource = typeof d.source === 'string' ? d.source : markdownSource;
                            setMarkdownEditMode(!!d.enabled);
                        }
                    });
                }

                // レンダリング済みの本文をその場で編集し、DOMの変更をMarkdownへ戻すモード。
                // Markdownの見た目を保ったまま編集できるようにし、入力は既存エディターへ同期する。
                function setMarkdownEditMode(enabled) {
                    if (enabled === markdownEditMode) return;
                    if (enabled) {
                        markdownEditMode = true;
                        document.body.classList.add('loomo-markdown-editing');
                        document.body.contentEditable = 'true';
                        document.body.spellcheck = false;
                        document.querySelectorAll('button, input, .heading-anchor, .loomo-outline-panel, .loomo-slide-indicator')
                            .forEach(el => el.contentEditable = 'false');
                        document.body.focus();
                        document.body.addEventListener('input', onRichEditInput);
                        document.body.addEventListener('change', onRichEditInput);
                        return;
                    }

                    markdownEditMode = false;
                    document.body.classList.remove('loomo-markdown-editing');
                    document.body.removeEventListener('input', onRichEditInput);
                    document.body.removeEventListener('change', onRichEditInput);
                    document.body.contentEditable = 'false';
                    if (previewMode === 'marp') renderMarp(markdownSource);
                    else if (latestBodyHtml !== null) applyBody(latestBodyHtml, true);   // 編集で DOM が控えとずれている
                }

                function onRichEditInput() {
                    if (!markdownEditMode) return;
                    clearTimeout(richEditTimer);
                    richEditTimer = setTimeout(() => {
                        const text = serializeMarkdown(document.body);
                        if (text === markdownSource) return;
                        markdownSource = text;
                        if (window.chrome?.webview)
                            window.chrome.webview.postMessage({ type: 'markdownEdited', text });
                    }, 180);
                }

                function inlineMarkdown(node) {
                    if (node.nodeType === Node.TEXT_NODE) return node.nodeValue || '';
                    if (node.nodeType !== Node.ELEMENT_NODE) return '';
                    const el = node;
                    if (el.classList.contains('heading-anchor') || el.classList.contains('code-copy-btn')) return '';
                    if (el.tagName === 'BR') return '  \n';
                    if (el.tagName === 'IMG') return '![' + (el.alt || '') + '](' + (el.getAttribute('src') || '') + ')';
                    const inner = Array.from(el.childNodes).map(inlineMarkdown).join('');
                    if (el.tagName === 'STRONG' || el.tagName === 'B') return '**' + inner + '**';
                    if (el.tagName === 'EM' || el.tagName === 'I') return '*' + inner + '*';
                    if (el.tagName === 'DEL' || el.tagName === 'S') return '~~' + inner + '~~';
                    if (el.tagName === 'CODE' && el.parentElement?.tagName !== 'PRE') return '`' + inner + '`';
                    if (el.tagName === 'A') return '[' + inner + '](' + (el.getAttribute('href') || '') + ')';
                    return inner;
                }

                function blockMarkdown(el, depth) {
                    const tag = el.tagName;
                    if (/^H[1-6]$/.test(tag)) return '#'.repeat(Number(tag[1])) + ' ' + inlineMarkdown(el) + '\n\n';
                    if (tag === 'P') return inlineMarkdown(el).trimEnd() + '\n\n';
                    if (tag === 'HR') return '---\n\n';
                    if (tag === 'PRE') return '```\n' + (el.textContent || '').replace(/\n?$/, '\n') + '```\n\n';
                    if (tag === 'DIV' && el.classList.contains('code-block')) {
                        const pre = el.querySelector('pre');
                        const code = pre?.textContent || '';
                        const lang = pre?.querySelector('code')?.className.match(/language-([^\s]+)/)?.[1] || '';
                        return '```' + lang + '\n' + code.replace(/\n?$/, '\n') + '```\n\n';
                    }
                    if (tag === 'BLOCKQUOTE') {
                        return Array.from(el.children).map(child => blockMarkdown(child, depth)).join('')
                            .split('\n').map(line => line ? '> ' + line : '>').join('\n').replace(/(?:>\n){2,}/g, '>\n') + '\n\n';
                    }
                    if (tag === 'UL' || tag === 'OL') {
                        const ordered = tag === 'OL';
                        let n = ordered ? Number(el.getAttribute('start') || 1) : 0;
                        return Array.from(el.children).map(li => {
                            const checkbox = li.querySelector(':scope > input[type="checkbox"]');
                            const prefix = ordered ? (n++) + '. ' : '- ';
                            const body = Array.from(li.childNodes).filter(n => n !== checkbox)
                                .map(n => n.nodeType === Node.ELEMENT_NODE && (n.tagName === 'UL' || n.tagName === 'OL')
                                    ? '\n' + blockMarkdown(n, depth + 1).split('\n').map(line => line ? '  ' + line : line).join('\n')
                                    : inlineMarkdown(n)).join('').trim();
                            const task = checkbox ? '[' + (checkbox.checked ? 'x' : ' ') + '] ' : '';
                            return prefix + task + body + '\n';
                        }).join('') + '\n';
                    }
                    if (tag === 'TABLE') {
                        const rows = Array.from(el.querySelectorAll('tr'));
                        if (!rows.length) return '';
                        const cells = row => Array.from(row.children).map(c => inlineMarkdown(c).replace(/\|/g, '\\|').trim());
                        const head = cells(rows[0]);
                        let out = '| ' + head.join(' | ') + ' |\n| ' + head.map(() => '---').join(' | ') + ' |\n';
                        out += rows.slice(1).map(row => '| ' + cells(row).join(' | ') + ' |').join('\n');
                        return out + '\n\n';
                    }
                    return inlineMarkdown(el).trimEnd() + '\n\n';
                }

                function serializeMarkdown(root) {
                    const frontmatter = /^---\r?\n[\s\S]*?\r?\n---\r?\n?/.exec(markdownSource)?.[0] || '';
                    const content = Array.from(root.children)
                        .filter(el => !isPageChrome(el))   // 一覧・ライトボックス等は本文ではない（書き戻さない）
                        .map(el => blockMarkdown(el, 0)).join('').replace(/\n{3,}/g, '\n\n').trim();
                    return frontmatter + (content ? content + '\n' : '');
                }

                // 初期化（モード別）。marp は生 Markdown を描画、document は従来どおり mermaid を描く。
                // スクリプトは head で走るので body 解析後に呼ぶ。
                function initPreview() {
                    if (previewMode === 'marp') {
                        if (typeof window.__marpSrc === 'string') renderMarp(window.__marpSrc);
                        else updateIndicator();
                    } else {
                        stampBody();   // mermaid が DOM を書き換える前に元の HTML を控える
                        renderMermaid();
                        buildOutline();
                    }
                }
                if (document.readyState === 'loading')
                    document.addEventListener('DOMContentLoaded', initPreview);
                else
                    initPreview();

                // 発表モードのページ送り（キーボード）。f で全画面。
                if (presentation) {
                    window.addEventListener('keydown', e => {
                        if (e.key === 'ArrowRight' || e.key === 'ArrowDown' || e.key === 'PageDown' || e.key === ' ') {
                            showSlide(slideIndex + 1); e.preventDefault();
                        } else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp' || e.key === 'PageUp') {
                            showSlide(slideIndex - 1); e.preventDefault();
                        } else if (e.key === 'Home') {
                            showSlide(0); e.preventDefault();
                        } else if (e.key === 'End') {
                            showSlide(slides.length - 1); e.preventDefault();
                        } else if (e.key === 'f' || e.key === 'F') {
                            if (document.fullscreenElement) document.exitFullscreen();
                            else document.documentElement.requestFullscreen();
                            e.preventDefault();
                        }
                    });
                }

                // preview→host(editor) も 1 フレーム 1 回へ間引いてメッセージの氾濫を防ぐ。
                window.addEventListener('scroll', () => {
                    if (presentation || suppressScrollMessage || reportScheduled || !window.chrome?.webview) return;
                    reportScheduled = true;
                    requestAnimationFrame(() => {
                        reportScheduled = false;
                        if (suppressScrollMessage) return;
                        lastPos = currentPos();
                        const message = { type: 'markdownPreviewScroll', ratio: lastPos.ratio, tail: lastPos.tail };
                        if (lastPos.line !== null) message.line = lastPos.line;
                        window.chrome.webview.postMessage(message);
                    });
                }, { passive: true });

                // アウトラインの強調はホスト起因のスクロール（suppressScrollMessage 中）でも更新したいので、
                // 上のエコー抑止とは別に間引く。
                window.addEventListener('scroll', () => {
                    if (!outlineEnabled || outlineScheduled) return;
                    outlineScheduled = true;
                    requestAnimationFrame(() => { outlineScheduled = false; updateOutlineActive(); });
                }, { passive: true });

                // --- クリップボードへコピー（https://page.loomo は secure context なので Clipboard API 可。失敗時は退避） ---
                function copyText(text) {
                    if (navigator.clipboard?.writeText) {
                        navigator.clipboard.writeText(text).catch(() => fallbackCopy(text));
                    } else {
                        fallbackCopy(text);
                    }
                }
                function fallbackCopy(text) {
                    const ta = document.createElement('textarea');
                    ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
                    document.body.appendChild(ta); ta.select();
                    try { document.execCommand('copy'); } catch (e) {}
                    document.body.removeChild(ta);
                }

                // --- コードブロックのコピーボタン ---
                // コードは <pre><code> の textContent から取る（表示中の HTML エンティティは
                // ブラウザが復元してくれるので、C# 側に生テキストを二重に埋め込む必要が無い）。
                document.addEventListener('click', e => {
                    if (markdownEditMode) return;
                    const btn = e.target.closest && e.target.closest('.code-copy-btn');
                    if (!btn) return;
                    const codeEl = btn.parentElement && btn.parentElement.querySelector('pre > code');
                    if (!codeEl) return;
                    copyText(codeEl.textContent);
                    btn.classList.add('copied');
                    setTimeout(() => btn.classList.remove('copied'), 700);
                });

                // --- 画像クリックで拡大表示（ライトボックス）。marp スライドでは行わない。 ---
                // 開いている間は documentElement を overflow:hidden にして背景（プレビュー本体）の
                // スクロールを止め、ホイールは拡大縮小、ドラッグは表示位置の移動に使う。
                let lightboxEl = null, lightboxImg = null;
                let lbScale = 1, lbTx = 0, lbTy = 0;
                let lbDragging = false, lbDragStartX = 0, lbDragStartY = 0, lbStartTx = 0, lbStartTy = 0;

                function applyLightboxTransform() {
                    if (lightboxImg) lightboxImg.style.transform = 'translate(' + lbTx + 'px,' + lbTy + 'px) scale(' + lbScale + ')';
                }
                function resetLightboxTransform() {
                    lbScale = 1; lbTx = 0; lbTy = 0;
                    applyLightboxTransform();
                }
                function closeLightbox() {
                    if (!lightboxEl) return;
                    lightboxEl.classList.remove('open');
                    document.documentElement.style.overflow = '';
                }
                function ensureLightbox() {
                    if (lightboxEl) return;
                    lightboxEl = document.createElement('div');
                    lightboxEl.className = 'loomo-lightbox';
                    // 背景（自分自身）のクリックだけ閉じる。画像上のクリックはドラッグ操作に使うため閉じない。
                    lightboxEl.addEventListener('click', ev => {
                        if (ev.target === lightboxEl) closeLightbox();
                    });
                    // ホイールは背景スクロールへ流さず拡大縮小に使う。
                    lightboxEl.addEventListener('wheel', ev => {
                        ev.preventDefault();
                        const factor = ev.deltaY < 0 ? 1.15 : 1 / 1.15;
                        lbScale = Math.min(8, Math.max(0.2, lbScale * factor));
                        applyLightboxTransform();
                    }, { passive: false });
                    lightboxImg = document.createElement('img');
                    lightboxImg.addEventListener('mousedown', ev => {
                        ev.preventDefault();
                        lbDragging = true;
                        lbDragStartX = ev.clientX; lbDragStartY = ev.clientY;
                        lbStartTx = lbTx; lbStartTy = lbTy;
                        lightboxImg.style.cursor = 'grabbing';
                    });
                    lightboxImg.addEventListener('dblclick', () => resetLightboxTransform());
                    window.addEventListener('mousemove', ev => {
                        if (!lbDragging) return;
                        lbTx = lbStartTx + (ev.clientX - lbDragStartX);
                        lbTy = lbStartTy + (ev.clientY - lbDragStartY);
                        applyLightboxTransform();
                    });
                    window.addEventListener('mouseup', () => {
                        if (!lbDragging) return;
                        lbDragging = false;
                        if (lightboxImg) lightboxImg.style.cursor = 'grab';
                    });
                    lightboxEl.appendChild(lightboxImg);
                    document.body.appendChild(lightboxEl);
                }
                // mermaid 図（インライン SVG）も同じライトボックスで拡大する。SVG を画像として渡すので、
                // 幅は viewBox の実寸に固定し（width="100%" のままだと画像の実寸が決まらない）、
                // 図の背景は透明なのでページの地色を敷く（暗い幕の上で淡色テーマの文字が消えないように）。
                function mermaidSvgToDataUrl(svg) {
                    const clone = svg.cloneNode(true);
                    const vb = svg.viewBox && svg.viewBox.baseVal;
                    const rect = svg.getBoundingClientRect();
                    clone.setAttribute('width', String((vb && vb.width) || rect.width));
                    clone.setAttribute('height', String((vb && vb.height) || rect.height));
                    clone.style.maxWidth = '';
                    if (!clone.getAttribute('xmlns')) clone.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
                    return 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(new XMLSerializer().serializeToString(clone));
                }
                document.addEventListener('click', e => {
                    if (isMarp || markdownEditMode) return;
                    const svg = e.target.closest && e.target.closest('pre.mermaid svg');
                    const img = svg ? null : e.target.closest && e.target.closest('img');
                    if (svg) {
                        if (e.target.closest('a')) return;
                    } else {
                        if (!img || (img.closest && img.closest('a'))) return;
                        if (img === lightboxImg) return;  // ライトボックス内の画像自体のクリック（ドラッグ後の click 含む）は無視
                    }
                    ensureLightbox();
                    if (svg) {
                        lightboxImg.src = mermaidSvgToDataUrl(svg);
                        lightboxImg.alt = '';
                        lightboxImg.style.background = getComputedStyle(document.body).backgroundColor;
                    } else {
                        lightboxImg.src = img.currentSrc || img.src;
                        lightboxImg.alt = img.alt || '';
                        lightboxImg.style.background = '';
                    }
                    resetLightboxTransform();
                    lightboxImg.style.cursor = 'grab';
                    lightboxEl.classList.add('open');
                    document.documentElement.style.overflow = 'hidden';
                });
                window.addEventListener('keydown', e => {
                    if (e.key === 'Escape') closeLightbox();
                });

                // GFM タスクリストのチェックボックスはプレビュー上で操作可能（disabled にしていない）。
                // トグルしたら対応するソース行（data-line）をホストへ伝え、エディタ側の実ファイルを書き換える。
                // 新しいチェック状態はソース側で計算し直す（ここでは行番号だけ伝える＝表示と実体が食い違わない）。
                document.addEventListener('change', e => {
                    const cb = e.target.closest && e.target.closest('.task-list-item input[type="checkbox"]');
                    if (!cb || !window.chrome?.webview) return;
                    if (markdownEditMode) {
                        onRichEditInput();
                        return;
                    }
                    const line = Number(cb.getAttribute('data-line'));
                    if (Number.isFinite(line))
                        window.chrome.webview.postMessage({ type: 'toggleTaskCheckbox', line });
                });

                // 同一ページ内アンカー（#見出し 等）はブラウザの既定ナビゲーションに任せず自前でスクロールする。
                // <base href> が本文の相対画像解決のため別オリジン（preview.loomo）を指しているので、
                // href="#id" を既定動作に委ねると base 側の URL への遷移になり、そこには何も配信されて
                // おらず到達不能ページに飛んでしまう（フラグメントは常に「今の文書」宛のはずが base 起点で
                // 解決されてしまう）。location.hash の代入は base の影響を受けないため安全に使える。
                function scrollToFragment(href) {
                    let id = href.slice(1);
                    // 見出し id は生の文字（% を含みうる）なので復号に失敗することがある。例外を投げると
                    // preventDefault 済みのクリックが何も起こさずに終わるので、失敗したら生のまま使う。
                    try { id = decodeURIComponent(id); } catch (e) {}
                    if (!id) return;
                    const target = document.getElementById(id) || document.getElementsByName(id)[0];
                    if (target) target.scrollIntoView();
                    try { history.replaceState(null, '', '#' + id); } catch (e) {}
                }

                // 本文中のリンク（<a href>）クリックはページ内遷移させず、ホスト（Loomo）へ振り分ける。
                // 同一ページ内アンカー（#見出し 等）だけは上の自前スクロールに任せる。見出しのパーマリンク
                // （.heading-anchor）はさらに「#見出しid」をクリップボードへコピーする。
                document.addEventListener('click', e => {
                    if (markdownEditMode) { e.preventDefault(); return; }
                    const anchor = e.target.closest && e.target.closest('a.heading-anchor');
                    if (anchor) {
                        const href = anchor.getAttribute('href') || '';
                        if (href.startsWith('#')) {
                            e.preventDefault();
                            copyText(href);
                            scrollToFragment(href);
                            anchor.classList.add('copied');
                            setTimeout(() => anchor.classList.remove('copied'), 700);
                        }
                        return;
                    }
                    const a = e.target.closest && e.target.closest('a[href]');
                    if (!a) return;
                    const href = a.getAttribute('href');
                    if (!href) return;
                    if (href.startsWith('#')) {
                        e.preventDefault();
                        scrollToFragment(href);
                        return;
                    }
                    if (!window.chrome?.webview) return;
                    e.preventDefault();
                    window.chrome.webview.postMessage({ type: 'linkClicked', href });
                });

                // 並べ替えられる表（table.loomo-sortable、ターミナルの出力を表にしたもの §39.5.1）：見出しを押すと
                // その列で並べ替え、もう一度押すと逆順。数だけの列（.tso-num）は数として比べる。本文差し替えで
                // 表ごと入れ替わっても効くよう、document で受ける。
                document.addEventListener('click', e => {
                    const th = e.target.closest && e.target.closest('table.loomo-sortable th');
                    if (!th || markdownEditMode) return;
                    const table = th.closest('table');
                    const body = table.tBodies[0];
                    if (!body) return;
                    const column = Array.prototype.indexOf.call(th.parentElement.children, th);
                    const descending = th.dataset.sort === 'asc';
                    for (const other of th.parentElement.children) delete other.dataset.sort;
                    th.dataset.sort = descending ? 'desc' : 'asc';
                    const numeric = th.classList.contains('tso-num');
                    const key = row => {
                        const text = (row.children[column]?.textContent || '').trim();
                        return numeric ? (parseFloat(text.replace(/,/g, '')) || 0) : text;
                    };
                    const rows = Array.from(body.rows);
                    rows.sort((a, b) => {
                        const x = key(a), y = key(b);
                        const order = numeric ? x - y : String(x).localeCompare(String(y), undefined, { numeric: true });
                        return descending ? -order : order;
                    });
                    for (const row of rows) body.appendChild(row);
                });

                // 画面サイズ・ペイン幅・表示切替で innerHeight/scrollHeight が変わると、絶対 scrollY を
                // 保つブラウザの挙動でエディタとの比率がズレる。resize 中は scroll エコーを止めて
                // （リフロー起因の scroll でエディタが飛ぶのを防ぐ）、最後に意図した比率へ貼り直す。
                window.addEventListener('resize', () => {
                    if (presentation) { layoutSlide(); return; }   // 発表：現在の1枚を再フィット
                    if (isMarp) { applyVerticalZoom(); return; }   // marp 縦並び：横幅に合わせ zoom 再計算
                    suppressScrollMessage = true;
                    if (resizeScheduled) return;
                    resizeScheduled = true;
                    requestAnimationFrame(() => {
                        resizeScheduled = false;
                        window.scrollTo(0, scrollYFor(lastPos));
                        requestAnimationFrame(() => requestAnimationFrame(() => { suppressScrollMessage = false; }));
                    });
                });
            })();
            </script>
            </head>
            <body{{bodyClass}}>{{marpBootstrap}}{{pageBody}}</body>
            </html>
            """;
    }

    /// <summary>保存名を正規の名前にする。自分のテーマ（<c>user:&lt;id&gt;</c>）はそのまま返す
    /// （各 Css は <see cref="UserThemes.TryGet"/> で Markdown プレビューのテーマを引いて組む）。</summary>
    public static string NormalizeStyle(string? styleName) =>
        UserThemes.IsUserKey(styleName?.Trim()) ? styleName!.Trim() :
        styleName?.Trim().ToLowerInvariant() switch
        {
            "dark" or "highcontrast" => "Dark",
            "light" => "Light",
            "github" or "githublight" => "GitHub",
            "nord" => "Nord",
            "tokyonight" => "TokyoNight",
            "onedark" => "OneDark",
            "solarizeddark" => "SolarizedDark",
            "monokai" => "Monokai",
            "gruvboxdark" => "GruvboxDark",
            "catppuccinmocha" => "CatppuccinMocha",
            "kanagawa" => "Kanagawa",
            "rosepine" => "RosePine",
            "everforestdark" => "EverforestDark",
            "nightowl" => "NightOwl",
            "ayudark" => "AyuDark",
            "solarizedlight" => "SolarizedLight",
            "catppuccinlatte" => "CatppuccinLatte",
            "rosepinedawn" => "RosePineDawn",
            "gruvboxlight" => "GruvboxLight",
            "onelight" => "OneLight",
            "githubdark" => "GitHubDark",
            "catppuccinfrappe" => "CatppuccinFrappe",
            "catppuccinmacchiato" => "CatppuccinMacchiato",
            "kanagawadragon" => "KanagawaDragon",
            "palenight" => "Palenight",
            "oxocarbon" => "Oxocarbon",
            "poimandres" => "Poimandres",
            "vesper" => "Vesper",
            "tokyonightday" => "TokyoNightDay",
            "everforestlight" => "EverforestLight",
            "ayulight" => "AyuLight",
            "kanagawalotus" => "KanagawaLotus",
            "tokyonightstorm" => "TokyoNightStorm",
            "tokyonightmoon" => "TokyoNightMoon",
            "rosepinemoon" => "RosePineMoon",
            "ayumirage" => "AyuMirage",
            "githubdarkdimmed" => "GitHubDarkDimmed",
            "gruvboxmaterial" => "GruvboxMaterial",
            "nightfox" => "Nightfox",
            "carbonfox" => "Carbonfox",
            "duskfox" => "Duskfox",
            "terafox" => "Terafox",
            "icebergdark" => "IcebergDark",
            "flexokidark" => "FlexokiDark",
            "zenburn" => "Zenburn",
            "melange" => "Melange",
            "modusvivendi" => "ModusVivendi",
            "synthwave84" => "Synthwave84",
            "cobalt2" => "Cobalt2",
            "horizon" => "Horizon",
            "materialocean" => "MaterialOcean",
            "andromeda" => "Andromeda",
            "sonokai" => "Sonokai",
            "tomorrownight" => "TomorrowNight",
            "dayfox" => "Dayfox",
            "iceberglight" => "IcebergLight",
            "flexokilight" => "FlexokiLight",
            "modusoperandi" => "ModusOperandi",
            "tomorrow" => "Tomorrow",
            "nightowllight" => "NightOwlLight",
            "papercolorlight" => "PaperColorLight",
            _ => "Dracula",
        };

    /// <summary>プレビューの配色（自分のテーマなら Markdown プレビューのテーマ、同梱なら下の表）。</summary>
    private static string PreviewCss(string styleName)
    {
        var key = NormalizeStyle(styleName);
        if (UserThemes.TryGet(CustomThemeKind.Preview, key) is { } u)
            return BaseCss(u.Hex("background"), u.Hex("foreground"), u.Hex("codeBackground"), u.Hex("border"),
                u.Hex("link"), u.Hex("heading"), u.Hex("strong"), u.Hex("dim"), u.Hex("code"));
        var c = BuiltInPreviewColors(key);
        return BaseCss(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8]);
    }

    /// <summary>同梱のプレビュー配色 9 色（背景・文字・コードの背景・罫線・リンク・見出し・強調・控えめ・コード）。
    /// 自分のテーマを「〜をもとに」作るときの写し元にもなる。</summary>
    internal static string[] BuiltInPreviewColors(string styleName) => NormalizeStyle(styleName) switch
    {
        "Light" => ["#FFFFFF", "#24292F", "#F6F8FA", "#D0D7DE", "#0969DA", "#8250DF", "#953800", "#57606A", "#116329"],
        "GitHub" => ["#FFFFFF", "#24292F", "#F6F8FA", "#D0D7DE", "#0969DA", "#24292F", "#CF222E", "#57606A", "#0550AE"],
        "Dark" => ["#1E1E1E", "#D4D4D4", "#252526", "#3C3C3C", "#4FC1FF", "#DCDCAA", "#CE9178", "#9CDCFE", "#B5CEA8"],
        "Nord" => ["#2E3440", "#D8DEE9", "#3B4252", "#4C566A", "#88C0D0", "#81A1C1", "#D08770", "#616E88", "#A3BE8C"],
        "TokyoNight" => ["#1A1B26", "#C0CAF5", "#24283B", "#414868", "#7AA2F7", "#BB9AF7", "#E0AF68", "#565F89", "#9ECE6A"],
        "OneDark" => ["#282C34", "#ABB2BF", "#21252B", "#3E4451", "#61AFEF", "#C678DD", "#E5C07B", "#5C6370", "#98C379"],
        "SolarizedDark" => ["#002B36", "#93A1A1", "#073642", "#586E75", "#268BD2", "#2AA198", "#CB4B16", "#586E75", "#859900"],
        "Monokai" => ["#272822", "#F8F8F2", "#3E3D32", "#49483E", "#66D9EF", "#F92672", "#FD971F", "#75715E", "#A6E22E"],
        "GruvboxDark" => ["#282828", "#EBDBB2", "#32302F", "#504945", "#83A598", "#FABD2F", "#FE8019", "#A89984", "#B8BB26"],
        "CatppuccinMocha" => ["#1E1E2E", "#CDD6F4", "#181825", "#313244", "#89B4FA", "#CBA6F7", "#FAB387", "#9399B2", "#A6E3A1"],
        "Kanagawa" => ["#1F1F28", "#DCD7BA", "#2A2A37", "#363646", "#7E9CD8", "#957FB8", "#FFA066", "#9C9A8E", "#98BB6C"],
        "RosePine" => ["#191724", "#E0DEF4", "#1F1D2E", "#403D52", "#C4A7E7", "#9CCFD8", "#EBBCBA", "#908CAA", "#F6C177"],
        "EverforestDark" => ["#2D353B", "#D3C6AA", "#343F44", "#475258", "#7FBBB3", "#A7C080", "#E69875", "#9DA9A0", "#DBBC7F"],
        "NightOwl" => ["#011627", "#D6DEEB", "#0B2942", "#1D3B53", "#82AAFF", "#C792EA", "#F78C6C", "#8BA1B1", "#ADDB67"],
        "AyuDark" => ["#0B0E14", "#BFBDB6", "#0F131A", "#1E232B", "#59C2FF", "#E6B450", "#F29668", "#8A9199", "#AAD94C"],
        "SolarizedLight" => ["#FDF6E3", "#586E75", "#EEE8D5", "#DDD6C1", "#268BD2", "#2AA198", "#CB4B16", "#93A1A1", "#6D8A00"],
        "CatppuccinLatte" => ["#EFF1F5", "#4C4F69", "#E6E9EF", "#CCD0DA", "#1E66F5", "#8839EF", "#D9730D", "#7C7F93", "#40A02B"],
        "RosePineDawn" => ["#FAF4ED", "#575279", "#F2E9E1", "#DFD8D0", "#907AA9", "#286983", "#B4637A", "#797593", "#3E7B7F"],
        "GruvboxLight" => ["#FBF1C7", "#3C3836", "#F2E5BC", "#D5C4A1", "#076678", "#B57614", "#9D0006", "#7C6F64", "#79740E"],
        "OneLight" => ["#FAFAFA", "#383A42", "#F0F0F1", "#D3D3D4", "#4078F2", "#A626A4", "#E45649", "#7C7F8A", "#50A14F"],
        "GitHubDark" => ["#0D1117", "#E6EDF3", "#161B22", "#30363D", "#58A6FF", "#D2A8FF", "#FFA657", "#8B949E", "#7EE787"],
        "CatppuccinFrappe" => ["#303446", "#C6D0F5", "#292C3C", "#414559", "#8CAAEE", "#CA9EE6", "#EF9F76", "#949CBB", "#A6D189"],
        "CatppuccinMacchiato" => ["#24273A", "#CAD3F5", "#1E2030", "#363A4F", "#8AADF4", "#C6A0F6", "#F5A97F", "#939AB7", "#A6DA95"],
        "KanagawaDragon" => ["#181616", "#C5C9C5", "#201D1D", "#393836", "#8BA4B0", "#8992A7", "#B6927B", "#A6A69C", "#8A9A7B"],
        "Palenight" => ["#292D3E", "#BFC7D5", "#242837", "#3A3F58", "#82AAFF", "#C792EA", "#F78C6C", "#8087AB", "#C3E88D"],
        "Oxocarbon" => ["#161616", "#F2F4F8", "#262626", "#393939", "#78A9FF", "#BE95FF", "#FF7EB6", "#A8A8A8", "#3DDBD9"],
        "Poimandres" => ["#1B1E28", "#E4F0FB", "#171922", "#303340", "#ADD7FF", "#5DE4C7", "#FCC5E9", "#767C9D", "#89DDFF"],
        "Vesper" => ["#101010", "#FFFFFF", "#161616", "#282828", "#FFC799", "#FFFFFF", "#FFC799", "#A0A0A0", "#99FFE4"],
        "TokyoNightDay" => ["#E1E2E7", "#3760BF", "#D0D5E3", "#B4B8CF", "#2E7DE9", "#9854F1", "#B15C00", "#6172B0", "#587539"],
        "EverforestLight" => ["#FDF6E3", "#5C6A72", "#F4F0D9", "#E0DCC7", "#3A94C5", "#8DA101", "#F57D26", "#939F91", "#35A77C"],
        "AyuLight" => ["#F8F9FA", "#5C6166", "#F0F1F2", "#DCDDDE", "#399EE6", "#FA8D3E", "#A37ACC", "#8A9199", "#86B300"],
        "KanagawaLotus" => ["#F2ECBC", "#545464", "#E7DBA0", "#D5CEA3", "#4D699B", "#624C83", "#CC6D00", "#8A8980", "#6F894E"],
        "TokyoNightStorm" => ["#24283B", "#C0CAF5", "#1F2335", "#3B4261", "#7AA2F7", "#BB9AF7", "#FF9E64", "#565F89", "#9ECE6A"],
        "TokyoNightMoon" => ["#222436", "#C8D3F5", "#1E2030", "#3B4261", "#82AAFF", "#C099FF", "#FF966C", "#636DA6", "#C3E88D"],
        "RosePineMoon" => ["#232136", "#E0DEF4", "#2A273F", "#44415A", "#3E8FB0", "#C4A7E7", "#EA9A97", "#6E6A86", "#3E8FB0"],
        "AyuMirage" => ["#1F2430", "#CCCAC2", "#1C212B", "#343F4C", "#73D0FF", "#DFBFFF", "#FFA659", "#707A8C", "#D5FF80"],
        "GitHubDarkDimmed" => ["#22272E", "#ADBAC7", "#2D333B", "#444C56", "#539BF5", "#B083F0", "#F69D50", "#768390", "#57AB5A"],
        "GruvboxMaterial" => ["#282828", "#D4BE98", "#32302F", "#504945", "#7DAEA3", "#D3869B", "#E78A4E", "#928374", "#A9B665"],
        "Nightfox" => ["#192330", "#CDCECF", "#212E3F", "#39506D", "#719CD6", "#9D79D6", "#F4A261", "#738091", "#81B29A"],
        "Carbonfox" => ["#161616", "#F2F4F8", "#252525", "#3D3D3D", "#78A9FF", "#BE95FF", "#FF7EB6", "#6E6F70", "#25BE6A"],
        "Duskfox" => ["#232136", "#E0DEF4", "#2D2A45", "#4B4673", "#569FBA", "#C4A7E7", "#EA9A97", "#817C9C", "#A3BE8C"],
        "Terafox" => ["#152528", "#E6EAEA", "#1D3337", "#254147", "#5A93AA", "#AD5C7C", "#FF8349", "#6D7F8B", "#7AA4A1"],
        "IcebergDark" => ["#161821", "#C6C8D1", "#1E2132", "#2E3244", "#84A0C6", "#A093C7", "#E2A478", "#6B7089", "#B4BE82"],
        "FlexokiDark" => ["#100F0F", "#CECDC3", "#1C1B1A", "#343331", "#4385BE", "#8B7EC8", "#DA702C", "#878580", "#879A39"],
        "Zenburn" => ["#3F3F3F", "#DCDCCC", "#383838", "#4F4F4F", "#8CD0D3", "#DC8CC3", "#DFAF8F", "#7F9F7F", "#7F9F7F"],
        "Melange" => ["#292522", "#ECE1D7", "#34302C", "#403A36", "#A3A9CE", "#CF9BC2", "#E49B5D", "#867462", "#85B695"],
        "ModusVivendi" => ["#000000", "#FFFFFF", "#1E1E1E", "#535353", "#2FAFFF", "#B6A0FF", "#FF9F80", "#989898", "#44BC44"],
        "Synthwave84" => ["#262335", "#F0EFF1", "#241B2F", "#34294F", "#03EDF9", "#FF7EDB", "#F97E72", "#848BBD", "#72F1B8"],
        "Cobalt2" => ["#193549", "#FFFFFF", "#15232D", "#234E6D", "#0088FF", "#FB94FF", "#FF9D00", "#0088FF", "#3AD900"],
        "Horizon" => ["#1C1E26", "#D5D8DA", "#232530", "#2E303E", "#26BBD9", "#EE64AE", "#FAB795", "#6C6F93", "#29D398"],
        "MaterialOcean" => ["#0F111A", "#A6ACCD", "#090B10", "#1F2233", "#82AAFF", "#C792EA", "#F78C6C", "#717CB4", "#C3E88D"],
        "Andromeda" => ["#23262E", "#D5CED9", "#1B1D23", "#373941", "#7CB7FF", "#C74DED", "#F39C12", "#8A8C93", "#96E072"],
        "Sonokai" => ["#2C2E34", "#E2E2E3", "#33353F", "#414550", "#76CCE0", "#B39DF3", "#F39660", "#7F8490", "#9ED072"],
        "TomorrowNight" => ["#1D1F21", "#C5C8C6", "#282A2E", "#373B41", "#81A2BE", "#B294BB", "#DE935F", "#969896", "#B5BD68"],
        "Dayfox" => ["#F6F2EE", "#3D2B5A", "#EBE5DF", "#D3C7BB", "#2848A9", "#6E33CE", "#955F61", "#837A72", "#396847"],
        "IcebergLight" => ["#E8E9EC", "#33374C", "#DCDFE7", "#CAD0DE", "#2D539E", "#7759B4", "#C57339", "#8389A3", "#668E3D"],
        "FlexokiLight" => ["#FFFCF0", "#100F0F", "#F2F0E5", "#DAD8CE", "#205EA6", "#5E409D", "#BC5215", "#6F6E69", "#66800B"],
        "ModusOperandi" => ["#FFFFFF", "#000000", "#F2F2F2", "#C4C4C4", "#0031A9", "#721045", "#973300", "#595959", "#006800"],
        "Tomorrow" => ["#FFFFFF", "#4D4D4C", "#EFEFEF", "#D6D6D6", "#4271AE", "#8959A8", "#F5871F", "#8E908C", "#718C00"],
        "NightOwlLight" => ["#FBFBFB", "#403F53", "#F0F0F0", "#D9D9D9", "#4876D6", "#994CC3", "#C96765", "#989FB1", "#08916A"],
        "PaperColorLight" => ["#EEEEEE", "#444444", "#E4E4E4", "#BCBCBC", "#0087AF", "#8700AF", "#D75F00", "#878787", "#008700"],
        _ => ["#282A36", "#F8F8F2", "#1E1F29", "#44475A", "#8BE9FD", "#BD93F9", "#FFB86C", "#6272A4", "#50FA7B"],
    };

    // 背景色の明度からネイティブ UI（既定スクロールバー等）の配色モードを決める。
    private static string ColorScheme(string hexBg)
    {
        var hex = hexBg.TrimStart('#');
        if (hex.Length < 6 || !int.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
            || !int.TryParse(hex.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
            || !int.TryParse(hex.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            return "dark";
        // 知覚輝度（簡易）。明るければ light。
        return (0.299 * r + 0.587 * g + 0.114 * b) > 140 ? "light" : "dark";
    }

    private static string BaseCss(
        string bg,
        string fg,
        string panel,
        string border,
        string link,
        string heading,
        string strong,
        string muted,
        string code)
    {
        return $$"""
            * { box-sizing: border-box; margin: 0; padding: 0; }
            html {
                color-scheme: {{ColorScheme(bg)}}; scrollbar-color: {{border}} transparent; scrollbar-width: thin;
                /* アウトラインの幅。ペインは狭いことが多いので画面幅にも上限を掛ける */
                --outline-w: min(240px, 38vw);
            }
            ::-webkit-scrollbar { width: 12px; height: 12px; }
            ::-webkit-scrollbar-track { background: transparent; }
            ::-webkit-scrollbar-thumb {
                background: {{border}};
                border-radius: 8px;
                border: 3px solid {{bg}};
                background-clip: padding-box;
            }
            ::-webkit-scrollbar-thumb:hover { background: {{muted}}; background-clip: padding-box; }
            ::-webkit-scrollbar-corner { background: transparent; }
            /* pre 等パネル内の横スクロールバーはパネル背景に馴染ませる */
            pre::-webkit-scrollbar-thumb { border-color: {{panel}}; }
            body {
                background: {{bg}};
                color: {{fg}};
                font-family: 'Segoe UI', Arial, sans-serif;
                font-size: 14px;
                line-height: 1.7;
                padding: 20px 24px 40px;
            }
            body.loomo-markdown-editing {
                outline: 1px solid {{link}};
                outline-offset: -1px;
                padding: 20px 24px 40px;
            }
            body.loomo-markdown-editing .heading-anchor,
            body.loomo-markdown-editing .code-copy-btn,
            body.loomo-markdown-editing .loomo-outline-panel { display: none; }
            body.loomo-markdown-editing [contenteditable="false"] { user-select: none; }
            h1, h2, h3, h4, h5, h6 {
                color: {{heading}};
                font-weight: 600;
                margin-top: 20px;
                margin-bottom: 8px;
                padding-bottom: 5px;
                border-bottom: 1px solid {{border}};
            }
            h1 { font-size: 1.8em; }
            h2 { font-size: 1.4em; }
            h3 { font-size: 1.15em; border-bottom: none; }
            h4, h5, h6 { font-size: 1em; border-bottom: none; color: {{fg}}; }
            p { margin: 10px 0; }
            a { color: {{link}}; text-decoration: none; }
            a:hover { text-decoration: underline; }
            strong { color: {{strong}}; font-weight: 600; }
            em { color: {{heading}}; font-style: italic; }
            del { color: {{muted}}; text-decoration: line-through; }
            code {
                background: {{panel}};
                color: {{code}};
                padding: 1px 5px;
                border-radius: 3px;
                font-family: 'Cascadia Code', Consolas, monospace;
                font-size: 0.88em;
            }
            pre {
                background: {{panel}};
                border: 1px solid {{border}};
                border-radius: 6px;
                padding: 14px 16px;
                overflow-x: auto;
                margin: 14px 0;
            }
            pre code {
                background: none;
                padding: 0;
                color: {{fg}};
                font-size: 0.87em;
                line-height: 1.5;
            }
            pre.mermaid {
                background: transparent;
                border: none;
                text-align: center;
            }
            pre.mermaid svg { max-width: 100%; cursor: zoom-in; }
            blockquote {
                border-left: 4px solid {{muted}};
                margin: 14px 0;
                padding: 8px 16px;
                color: {{muted}};
                background: {{panel}};
                border-radius: 0 4px 4px 0;
            }
            blockquote p { margin: 4px 0; }
            ul, ol { padding-left: 24px; margin: 0; }
            li { margin-bottom: 0; line-height: 1.5; }
            li > p { margin: 2px 0; }
            table { border-collapse: collapse; width: 100%; margin: 14px 0; }
            th, td { border: 1px solid {{border}}; padding: 7px 12px; text-align: left; }
            th { background: {{panel}}; color: {{fg}}; font-weight: 600; }
            img { max-width: 100%; border-radius: 4px; display: block; margin: 8px 0; cursor: zoom-in; }
            hr { border: none; border-top: 1px solid {{border}}; margin: 20px 0; }

            /* GFM タスクリスト（- [ ] / - [x]）：箇条書きマーカーを消してチェックボックスに差し替える。
               <li> 自体は動かさず（負マージンを載せるとネスト各段で左へ寄り、入れ子のインデントが
               24px/段→実質 4px/段に潰れる）、チェックボックスだけをマーカー溝へ負マージンで吊るして
               本文位置を通常リストと揃える。 */
            li.task-list-item { list-style: none; }
            li.task-list-item input[type="checkbox"] { margin: 0 6px 0 -20px; vertical-align: middle; cursor: pointer; }

            /* 見出しのパーマリンク（ホバーで # が出て、クリックでアンカーをコピー） */
            h1, h2, h3, h4, h5, h6 { position: relative; }
            .heading-anchor {
                position: absolute; left: -1.1em; color: {{muted}}; opacity: 0;
                text-decoration: none; font-weight: 400; transition: opacity .1s;
            }
            h1:hover .heading-anchor, h2:hover .heading-anchor, h3:hover .heading-anchor,
            h4:hover .heading-anchor, h5:hover .heading-anchor, h6:hover .heading-anchor { opacity: 1; }
            .heading-anchor.copied { opacity: 1; color: {{link}}; }

            /* コードブロックのコピーボタン（ホバーで表示） */
            .code-block { position: relative; }
            .code-block pre { margin: 14px 0; }
            .code-copy-btn {
                position: absolute; top: 8px; right: 8px; opacity: 0;
                background: {{bg}}; color: {{muted}}; border: 1px solid {{border}};
                border-radius: 4px; padding: 2px 7px; font-size: 12px; cursor: pointer;
                transition: opacity .1s;
            }
            .code-block:hover .code-copy-btn { opacity: .85; }
            .code-copy-btn:hover { color: {{fg}}; }
            .code-copy-btn.copied { opacity: 1; color: {{link}}; border-color: {{link}}; }

            /* diff / patch フェンス：行頭記号による追加・削除・ハンクの色分け */
            .diff-add { display: block; background: rgba(46, 160, 67, .15); }
            .diff-del { display: block; background: rgba(248, 81, 73, .15); }
            .diff-hunk { display: block; color: {{link}}; }
            .diff-meta { display: block; color: {{muted}}; }

            /* 脚注（[^id] / [^id]: 説明） */
            .footnotes { margin-top: 28px; font-size: .9em; color: {{muted}}; }
            .footnotes hr { margin: 0 0 12px; }
            .footnotes ol { padding-left: 20px; }
            .footnote-ref, .footnote-backref { color: {{link}}; text-decoration: none; }
            .footnote-ref { padding: 0 2px; }

            /* 目次（[[toc]] / [toc]） */
            nav.toc {
                background: {{panel}}; border: 1px solid {{border}}; border-radius: 6px;
                padding: 10px 16px; margin: 14px 0;
            }
            nav.toc ul { list-style: none; padding-left: 0; margin: 0; }
            nav.toc li { margin: 2px 0; }
            nav.toc a { color: {{fg}}; }
            nav.toc a:hover { color: {{link}}; }

            /* アウトライン（見出し一覧）：ヘッダーのトグルで表示。ページ右端に固定し、本文の右余白を空ける。
               見出しの無い文書では JS が body の class を付けない＝余白も空かない。 */
            body.loomo-outline { padding-right: calc(var(--outline-w) + 24px); }
            .loomo-outline-panel {
                position: fixed; top: 0; right: 0; bottom: 0; width: var(--outline-w);
                background: {{panel}}; border-left: 1px solid {{border}};
                overflow-y: auto; padding: 12px 0 24px; font-size: 12px; z-index: 5;
            }
            .loomo-outline-title {
                color: {{muted}}; font-size: 11px; letter-spacing: .08em;
                padding: 0 12px 6px; border-bottom: 1px solid {{border}}; margin-bottom: 6px;
            }
            .loomo-outline-panel nav { display: flex; flex-direction: column; }
            .loomo-outline-panel a {
                color: {{fg}}; padding: 3px 12px; line-height: 1.4; text-decoration: none;
                border-left: 2px solid transparent;
                white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
            }
            .loomo-outline-panel a:hover { color: {{link}}; background: {{bg}}; text-decoration: none; }
            .loomo-outline-panel a.active { color: {{link}}; border-left-color: {{link}}; }
            .loomo-outline-panel a.outline-h1 { font-weight: 600; }
            .loomo-outline-panel a.collapsed-hidden { display: none; }
            .loomo-outline-twisty {
                display: inline-block; width: 12px; margin-right: 2px; text-align: center;
                color: {{muted}}; font-weight: normal; transform: rotate(90deg); transition: transform .1s;
            }
            .loomo-outline-panel a.collapsed .loomo-outline-twisty { transform: none; }
            .loomo-outline-twisty:hover { color: {{link}}; }
            .loomo-outline-all {
                float: right; border: none; background: transparent; color: {{muted}};
                font-size: 12px; line-height: 1; padding: 0 2px; cursor: pointer;
            }
            .loomo-outline-all:hover { color: {{link}}; }
            /* 狭いペインでは一覧が本文の幅を食う（240px でも 38vw でも、横に並べると本文が細る）。右端の細い帯に畳み、
               触れたとき（キーボードなら中へ焦点が入ったとき）だけ本文の上へ重ねて開く。 */
            @media (max-width: 560px) {
                html { --outline-w: 22px; }
                body.loomo-outline { padding-right: calc(var(--outline-w) + 16px); }
                .loomo-outline-panel { overflow: hidden; padding-top: 8px; cursor: default; }
                .loomo-outline-panel::before {
                    content: '≡'; display: block; text-align: center; color: {{muted}}; font-size: 14px;
                }
                body:not(.loomo-outline-pinned) .loomo-outline-panel:not(:hover):not(:focus-within) > * { display: none; }
                .loomo-outline-panel:hover, .loomo-outline-panel:focus-within {
                    width: min(260px, 85vw); overflow-y: auto; padding-top: 12px;
                    box-shadow: -6px 0 18px rgba(0, 0, 0, .35);
                }
                /* 開いたまま（帯を押した）：本文の上に重ねず、横に並べて幅を分ける——目次を見ながら本文を読むため。 */
                body.loomo-outline-pinned { --outline-w: min(200px, 42vw); }
                body.loomo-outline-pinned .loomo-outline-panel {
                    width: var(--outline-w); overflow-y: auto; padding-top: 12px; box-shadow: none;
                }
                body.loomo-outline-pinned .loomo-outline-panel::before,
                .loomo-outline-panel:hover::before, .loomo-outline-panel:focus-within::before { display: none; }
                body.loomo-outline-pinned .loomo-outline-title::after { content: ' · 開いたまま'; }
            }
            /* PDF エクスポート（PrintToPdfAsync＝表示のまま印刷）には持ち込まない。position:fixed は
               全ページに焼き付き、右余白のぶん本文が細く潰れる。 */
            @media print {
                body.loomo-outline { padding-right: 24px; }
                .loomo-outline-panel { display: none; }
            }

            /* 画像クリックのライトボックス（拡大表示・ホイールで拡大縮小・ドラッグで移動） */
            .loomo-lightbox {
                position: fixed; inset: 0; background: rgba(0,0,0,.85);
                display: none; align-items: center; justify-content: center;
                z-index: 1000; cursor: zoom-out; padding: 24px;
                overflow: hidden; user-select: none; touch-action: none;
            }
            .loomo-lightbox.open { display: flex; }
            .loomo-lightbox img {
                max-width: 100%; max-height: 100%; margin: 0;
                border-radius: 4px; box-shadow: 0 8px 40px rgba(0,0,0,.6);
                cursor: grab; transform-origin: center center;
            }

            /* コードブロックのシンタックスハイライト（Loomo エディタと同じ字句解析器のトークン種別） */
            .tok-kw { color: {{strong}}; }
            .tok-ty { color: {{heading}}; }
            .tok-str { color: {{code}}; }
            .tok-cm { color: {{muted}}; font-style: italic; }
            .tok-num { color: {{link}}; }
            .tok-pp { color: {{strong}}; }
            .tok-at { color: {{heading}}; }
            .tok-fn { color: {{heading}}; }

            /* --- marp スライド表示（marp:true 文書のみ。非 marp は通常ドキュメント表示） --- */
            /* 既定＝縦並びで全スライドをスクロール一覧（zoom は JS が横幅に合わせて設定）。 */
            body.loomo-vertical { padding: 16px 0 40px; background: #000; }
            body.loomo-vertical #marp-root .marpit { margin: 0 auto; }
            body.loomo-vertical #marp-root section { margin: 0 auto 24px; box-shadow: 0 8px 40px rgba(0,0,0,.5); }

            /* オプション＝発表（1枚ずつ）。JS が transform で 1 枚だけ中央へ拡大する。 */
            body.loomo-present { padding: 0; overflow: hidden; height: 100vh; background: #000; }
            body.loomo-present #marp-root { position: fixed; inset: 0; overflow: hidden; }
            .loomo-slide-indicator {
                position: fixed; right: 14px; bottom: 12px; z-index: 10;
                font-size: 12px; color: {{muted}}; background: {{panel}};
                padding: 3px 10px; border-radius: 12px; opacity: .85; pointer-events: none;
            }
            """;
    }
}
