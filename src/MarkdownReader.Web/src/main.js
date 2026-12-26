import { basicSetup } from "codemirror";
import { markdown, markdownLanguage } from "@codemirror/lang-markdown";
import { languages } from "@codemirror/language-data";
import { EditorState } from "@codemirror/state";
import { EditorView, keymap } from "@codemirror/view";
import { defaultKeymap, historyKeymap, indentWithTab } from "@codemirror/commands";
import { openSearchPanel } from "@codemirror/search";
import hljs from "highlight.js/lib/common";

const app = document.getElementById("app");
const editorHost = document.getElementById("editor");
const preview = document.getElementById("preview-content");
const previewScroll = document.getElementById("preview-scroll");
const splitter = document.getElementById("splitter");
const tocButton = document.getElementById("toc-button");
const tocPanel = document.getElementById("toc-panel");
const tocList = document.getElementById("toc-list");
const lightbox = document.getElementById("lightbox");
const lightboxImage = document.getElementById("lightbox-image");
const lightboxClose = document.getElementById("lightbox-close");

let currentPath = "";
let currentOutline = [];
let applyingHostDocument = false;
let renderTimer = 0;
let syncAnchors = [];
let anchorRefreshTimer = 0;
let selectedSourceText = "";
let sourceHighlightTimer = 0;
const scrollStateByPath = new Map();
let pendingScrollRestore = null;
let scrollRestoreGeneration = 0;

const post = (payload) => {
  window.chrome?.webview?.postMessage(JSON.stringify(payload));
};

const editorView = new EditorView({
  parent: editorHost,
  state: EditorState.create({
    doc: "",
    extensions: [
      basicSetup,
      markdown({
        base: markdownLanguage,
        codeLanguages: languages,
        addKeymap: true
      }),
      EditorView.lineWrapping,
      EditorView.theme({
        "&": { height: "100%" },
        ".cm-content": { paddingBottom: "100px" }
      }),
      keymap.of([
        { key: "Mod-s", run: () => { post({ type: "saveRequested" }); return true; } },
        { key: "Mod-o", run: () => { post({ type: "openRequested" }); return true; } },
        { key: "Mod-Shift-o", run: () => { post({ type: "openFolderRequested" }); return true; } },
        { key: "Mod-Shift-f", run: () => { post({ type: "folderSearchRequested" }); return true; } },
        { key: "Mod-f", run: openSearchPanel },
        indentWithTab,
        ...historyKeymap,
        ...defaultKeymap
      ]),
      EditorView.updateListener.of((update) => {
        if (update.docChanged && !applyingHostDocument) {
          post({ type: "contentChanged", content: update.state.doc.toString() });
          scheduleRenderRequest();
        }

        if (update.selectionSet || update.docChanged) {
          const selection = update.state.selection.main;
          const head = selection.head;
          const line = update.state.doc.lineAt(head);
          selectedSourceText = selection.empty
            ? ""
            : update.state.sliceDoc(selection.from, selection.to);
          scheduleSourceHighlight();
          post({
            type: "selectionChanged",
            line: line.number,
            column: head - line.from + 1,
            selectedCharacters: selection.to - selection.from
          });
        }
      })
    ]
  })
});

function scheduleRenderRequest() {
  window.clearTimeout(renderTimer);
  renderTimer = window.setTimeout(() => {
    post({
      type: "renderRequested",
      content: editorView.state.doc.toString(),
      path: currentPath
    });
  }, 140);
}

function setContent(content) {
  applyingHostDocument = true;
  editorView.dispatch({
    changes: {
      from: 0,
      to: editorView.state.doc.length,
      insert: content ?? ""
    }
  });
  applyingHostDocument = false;
  updateEmptyState();
}

function updateEmptyState() {
  app.dataset.empty = (!currentPath && editorView.state.doc.length === 0).toString();
}

function readCurrentScrollState() {
  return {
    editorTop: editorScroller.scrollTop,
    previewTop: previewScroll.scrollTop
  };
}

function rememberCurrentScrollState() {
  if (!currentPath || pendingScrollRestore) {
    return;
  }
  scrollStateByPath.set(currentPath, readCurrentScrollState());
}

function cancelPendingScrollRestore() {
  scrollRestoreGeneration++;
  pendingScrollRestore = null;
}

function applyPendingScrollRestore(generation) {
  if (!pendingScrollRestore || pendingScrollRestore.generation !== generation) {
    return;
  }

  editorScroller.scrollTop = clamp(
    pendingScrollRestore.editorTop,
    0,
    Math.max(0, editorScroller.scrollHeight - editorScroller.clientHeight)
  );
  previewScroll.scrollTop = clamp(
    pendingScrollRestore.previewTop,
    0,
    Math.max(0, previewScroll.scrollHeight - previewScroll.clientHeight)
  );
}

function restoreScrollState(path) {
  const state = scrollStateByPath.get(path) ?? { editorTop: 0, previewTop: 0 };
  const generation = ++scrollRestoreGeneration;
  pendingScrollRestore = {
    path,
    generation,
    editorTop: state.editorTop,
    previewTop: state.previewTop
  };

  requestAnimationFrame(() => {
    editorView.requestMeasure();
    requestAnimationFrame(() => applyPendingScrollRestore(generation));
  });
  window.setTimeout(() => applyPendingScrollRestore(generation), 80);
  window.setTimeout(() => applyPendingScrollRestore(generation), 240);
  window.setTimeout(() => {
    applyPendingScrollRestore(generation);
    if (pendingScrollRestore?.generation === generation) {
      pendingScrollRestore = null;
    }
  }, 600);
}

function applyPreview(html, preserveScroll = true) {
  const previousPreviewTop = previewScroll.scrollTop;
  preview.innerHTML = html ?? "";

  preview.querySelectorAll("h1, h2, h3, h4, h5, h6").forEach((heading, index) => {
    if (!heading.id) {
      heading.id = `heading-${index + 1}`;
    }
  });

  preview.querySelectorAll("pre code").forEach((block) => {
    try {
      hljs.highlightElement(block);
    } catch {
      // A malformed language class should not block the rest of the document.
    }
  });
  if (preserveScroll) {
    requestAnimationFrame(() => {
      if (!pendingScrollRestore) {
        previewScroll.scrollTop = previousPreviewTop;
      }
    });
  }
  scheduleAnchorRefresh();
  scheduleSourceHighlight();
}

function applyOutline(outline) {
  currentOutline = Array.isArray(outline) ? outline : [];
  tocList.replaceChildren();
  for (const item of currentOutline) {
    const button = document.createElement("button");
    button.type = "button";
    button.dataset.level = String(item.level);
    button.textContent = item.text;
    button.title = item.text;
    button.addEventListener("click", () => {
      const heading = document.getElementById(item.id);
      heading?.scrollIntoView({ behavior: "smooth", block: "start" });
      closeToc();
    });
    tocList.appendChild(button);
  }
  tocButton.style.visibility = currentOutline.length > 0 ? "visible" : "hidden";
  scheduleAnchorRefresh();
}

function normalizeSourceNeedle(source) {
  var text = (source ?? "").trim();
  if (!text) {
    return "";
  }

  const image = text.match(/^!\[([^\]]*)\]\([^)]+\)$/);
  if (image) {
    text = image[1];
  }

  text = text
    .replace(/\[([^\]]+)\]\([^)]+\)/g, "$1")
    .replace(/^(?:#{1,6}\s+|>\s?|[-+*]\s+(?:\[[ xX]\]\s+)?)/, "")
    .replace(/(\*\*|__|~~)(.*?)\1/g, "$2")
    .replace(/`([^`]+)`/g, "$1");

  return text.replace(/\s+/g, "");
}

function clearSourceHighlight() {
  preview.querySelectorAll(".source-sync-highlight").forEach((element) => {
    const parent = element.parentNode;
    if (!parent) {
      return;
    }
    parent.replaceChild(document.createTextNode(element.textContent ?? ""), element);
    parent.normalize();
  });
  preview.querySelectorAll(".source-sync-image-highlight").forEach((image) => {
    image.classList.remove("source-sync-image-highlight");
  });
}

function getPreviewTextNodes() {
  const walker = document.createTreeWalker(preview, NodeFilter.SHOW_TEXT, {
    acceptNode(node) {
      const parent = node.parentElement;
      if (!parent || !node.nodeValue?.trim()) {
        return NodeFilter.FILTER_REJECT;
      }
      if (parent.closest("script, style, .source-sync-highlight")) {
        return NodeFilter.FILTER_REJECT;
      }
      return NodeFilter.FILTER_ACCEPT;
    }
  });

  const nodes = [];
  while (walker.nextNode()) {
    nodes.push(walker.currentNode);
  }
  return nodes;
}

function highlightImageByAlt(needle) {
  const image = [...preview.querySelectorAll("img")].find(
    (candidate) => candidate.alt.replace(/\s+/g, "") === needle
  );
  if (!image) {
    return false;
  }

  image.classList.add("source-sync-image-highlight");
  image.scrollIntoView({ block: "nearest", behavior: "smooth" });
  return true;
}

function highlightTextInPreview(needle) {
  const nodes = getPreviewTextNodes();
  let compactText = "";
  const positions = [];

  for (const node of nodes) {
    const value = node.nodeValue ?? "";
    for (let offset = 0; offset < value.length; offset++) {
      if (/\s/.test(value[offset])) {
        continue;
      }
      compactText += value[offset];
      positions.push({ node, offset });
    }
  }

  const matchIndex = compactText.indexOf(needle);
  if (matchIndex < 0) {
    return false;
  }

  const start = positions[matchIndex];
  const end = positions[matchIndex + needle.length - 1];
  if (!start || !end) {
    return false;
  }

  const range = document.createRange();
  range.setStart(start.node, start.offset);
  range.setEnd(end.node, end.offset + 1);
  const affectedNodes = nodes.filter((node) => range.intersectsNode(node)).reverse();
  let firstHighlight = null;

  for (const node of affectedNodes) {
    const startOffset = node === start.node ? start.offset : 0;
    const endOffset = node === end.node ? end.offset + 1 : node.nodeValue.length;
    if (endOffset <= startOffset) {
      continue;
    }

    const nodeRange = document.createRange();
    nodeRange.setStart(node, startOffset);
    nodeRange.setEnd(node, endOffset);
    const highlight = document.createElement("span");
    highlight.className = "source-sync-highlight";
    nodeRange.surroundContents(highlight);
    firstHighlight ??= highlight;
  }

  firstHighlight?.scrollIntoView({ block: "nearest", behavior: "smooth" });
  return firstHighlight !== null;
}

function updateSourceHighlight() {
  clearSourceHighlight();
  const needle = normalizeSourceNeedle(selectedSourceText);
  if (!needle) {
    return;
  }

  if (!highlightImageByAlt(needle)) {
    highlightTextInPreview(needle);
  }
}

function scheduleSourceHighlight() {
  window.clearTimeout(sourceHighlightTimer);
  if (!selectedSourceText) {
    clearSourceHighlight();
    return;
  }

  sourceHighlightTimer = window.setTimeout(() => {
    if (app.dataset.mode === "editor") {
      return;
    }
    updateSourceHighlight();
  }, 90);
}

function setTheme(theme) {
  const actualTheme = theme === "system"
    ? (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light")
    : theme;
  document.documentElement.dataset.theme = actualTheme;
  document.documentElement.dataset.colorMode = actualTheme;
  document.getElementById("github-dark-style").media = actualTheme === "dark" ? "all" : "not all";
  document.getElementById("highlight-light-style").media = actualTheme === "dark" ? "not all" : "all";
  document.getElementById("highlight-dark-style").media = actualTheme === "dark" ? "all" : "not all";
}

function setMode(mode) {
  app.dataset.mode = ["editor", "split", "preview", "reading"].includes(mode) ? mode : "split";
  if (app.dataset.mode === "editor") {
    requestAnimationFrame(() => editorView.requestMeasure());
  }
  if (app.dataset.mode === "split") {
    requestAnimationFrame(() => {
      editorView.requestMeasure();
      refreshSyncAnchors();
      scheduleSourceHighlight();
    });
  }
}

function insertText(text) {
  const selection = editorView.state.selection.main;
  editorView.dispatch({
    changes: { from: selection.from, to: selection.to, insert: text },
    selection: { anchor: selection.from + text.length }
  });
  editorView.focus();
}

function scrollEditorToLine(lineNumber) {
  cancelPendingScrollRestore();
  const state = editorView.state;
  const line = state.doc.line(Math.min(Math.max(1, lineNumber), state.doc.lines));
  editorView.dispatch({
    selection: { anchor: line.from },
    effects: EditorView.scrollIntoView(line.from, { y: "center" })
  });
  editorView.focus();
}

const editorScroller = editorView.scrollDOM;
editorScroller.addEventListener("scroll", rememberCurrentScrollState, { passive: true });
previewScroll.addEventListener("scroll", rememberCurrentScrollState, { passive: true });
editorScroller.addEventListener("wheel", cancelPendingScrollRestore, { passive: true });
previewScroll.addEventListener("wheel", cancelPendingScrollRestore, { passive: true });
editorScroller.addEventListener("pointerdown", cancelPendingScrollRestore, { passive: true });
previewScroll.addEventListener("pointerdown", cancelPendingScrollRestore, { passive: true });

function clamp(value, minimum, maximum) {
  return Math.min(maximum, Math.max(minimum, value));
}

function scheduleAnchorRefresh() {
  window.clearTimeout(anchorRefreshTimer);
  anchorRefreshTimer = window.setTimeout(refreshSyncAnchors, 70);
}

function refreshSyncAnchors() {
  if (app.dataset.mode !== "split") {
    syncAnchors = [];
    return;
  }

  const previewBounds = previewScroll.getBoundingClientRect();
  const anchors = [];
  for (const item of currentOutline) {
    const heading = document.getElementById(item.id);
    if (!heading) {
      continue;
    }

    const previewTop = heading.getBoundingClientRect().top - previewBounds.top + previewScroll.scrollTop;
    anchors.push({
      line: Math.max(1, Number(item.line) || 1),
      previewTop: Math.max(0, previewTop)
    });
  }

  anchors.sort((left, right) => left.line - right.line || left.previewTop - right.previewTop);
  const unique = [];
  for (const anchor of anchors) {
    const previous = unique.at(-1);
    if (!previous || previous.line !== anchor.line) {
      unique.push(anchor);
    }
  }

  if (unique.length === 0 || unique[0].line > 1) {
    unique.unshift({ line: 1, previewTop: 0 });
  }

  const finalLine = Math.max(1, editorView.state.doc.lines);
  const finalTop = Math.max(0, previewScroll.scrollHeight - previewScroll.clientHeight);
  const last = unique.at(-1);
  if (!last || last.line < finalLine) {
    unique.push({ line: finalLine, previewTop: finalTop });
  } else {
    last.previewTop = finalTop;
  }

  syncAnchors = unique;
}

function interpolate(value, inputStart, inputEnd, outputStart, outputEnd) {
  if (inputEnd <= inputStart) {
    return outputEnd;
  }
  const progress = clamp((value - inputStart) / (inputEnd - inputStart), 0, 1);
  return outputStart + ((outputEnd - outputStart) * progress);
}

function lineAtEditorViewport() {
  const block = editorView.lineBlockAtHeight(editorScroller.scrollTop + 8);
  return editorView.state.doc.lineAt(block.from).number;
}

function previewOffsetForLine(lineNumber) {
  if (syncAnchors.length < 2) {
    const sourceMax = editorScroller.scrollHeight - editorScroller.clientHeight;
    const targetMax = previewScroll.scrollHeight - previewScroll.clientHeight;
    return sourceMax > 0 && targetMax > 0
      ? (editorScroller.scrollTop / sourceMax) * targetMax
      : 0;
  }

  for (let index = 0; index < syncAnchors.length - 1; index++) {
    const current = syncAnchors[index];
    const next = syncAnchors[index + 1];
    if (lineNumber <= next.line) {
      return interpolate(lineNumber, current.line, next.line, current.previewTop, next.previewTop);
    }
  }

  return syncAnchors.at(-1).previewTop;
}

function sourceLineForPreviewOffset(previewTop) {
  if (syncAnchors.length < 2) {
    const sourceMax = editorScroller.scrollHeight - editorScroller.clientHeight;
    const targetMax = previewScroll.scrollHeight - previewScroll.clientHeight;
    return targetMax > 0
      ? 1 + ((previewTop / targetMax) * Math.max(0, editorView.state.doc.lines - 1))
      : 1;
  }

  for (let index = 0; index < syncAnchors.length - 1; index++) {
    const current = syncAnchors[index];
    const next = syncAnchors[index + 1];
    if (previewTop <= next.previewTop) {
      return interpolate(previewTop, current.previewTop, next.previewTop, current.line, next.line);
    }
  }

  return editorView.state.doc.lines;
}

function editorOffsetForLine(lineNumber) {
  const state = editorView.state;
  const line = state.doc.line(clamp(Math.round(lineNumber), 1, state.doc.lines));
  return Math.max(0, editorView.lineBlockAt(line.from).top - 8);
}

function performPreviewToSourceSync() {
  refreshSyncAnchors();
  const lineNumber = sourceLineForPreviewOffset(previewScroll.scrollTop);
  editorScroller.scrollTop = clamp(
    editorOffsetForLine(lineNumber),
    0,
    Math.max(0, editorScroller.scrollHeight - editorScroller.clientHeight)
  );
}

function performSourceToPreviewSync() {
  refreshSyncAnchors();
  previewScroll.scrollTop = clamp(
    previewOffsetForLine(lineAtEditorViewport()),
    0,
    Math.max(0, previewScroll.scrollHeight - previewScroll.clientHeight)
  );
}

function startResize(event) {
  if (event.button !== 0) {
    return;
  }

  event.preventDefault();
  document.body.classList.add("resizing");
  const bounds = app.getBoundingClientRect();
  const onMove = (moveEvent) => {
    const ratio = Math.min(0.76, Math.max(0.24, (moveEvent.clientX - bounds.left) / bounds.width));
    document.documentElement.style.setProperty("--editor-width", `${Math.round(ratio * 100)}%`);
    scheduleAnchorRefresh();
  };
  const onUp = () => {
    document.body.classList.remove("resizing");
    window.removeEventListener("pointermove", onMove);
    window.removeEventListener("pointerup", onUp);
    editorView.requestMeasure();
    refreshSyncAnchors();
  };

  window.addEventListener("pointermove", onMove);
  window.addEventListener("pointerup", onUp);
}

splitter.addEventListener("pointerdown", startResize);
splitter.addEventListener("keydown", (event) => {
  if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") {
    return;
  }

  const current = Number.parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--editor-width")) || 50;
  document.documentElement.style.setProperty(
    "--editor-width",
    `${Math.min(76, Math.max(24, current + (event.key === "ArrowLeft" ? -2 : 2)))}%`
  );
  event.preventDefault();
});

function openToc() {
  tocPanel.classList.add("open");
  tocButton.setAttribute("aria-expanded", "true");
}

function closeToc() {
  tocPanel.classList.remove("open");
  tocButton.setAttribute("aria-expanded", "false");
}

tocButton.addEventListener("click", () => {
  if (tocPanel.classList.contains("open")) {
    closeToc();
  } else {
    openToc();
  }
});

function blobToBase64(blob) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result).split(",", 2)[1]);
    reader.onerror = reject;
    reader.readAsDataURL(blob);
  });
}

editorView.contentDOM.addEventListener("paste", async (event) => {
  const imageItem = [...(event.clipboardData?.items ?? [])].find((item) => item.type.startsWith("image/"));
  if (!imageItem) {
    return;
  }

  const file = imageItem.getAsFile();
  if (!file) {
    return;
  }

  event.preventDefault();
  post({
    type: "imagePaste",
    base64: await blobToBase64(file),
    name: `pasted-image-${Date.now()}.png`
  });
});

editorView.contentDOM.addEventListener("dragover", (event) => {
  if ([...(event.dataTransfer?.items ?? [])].some((item) => item.kind === "file")) {
    event.preventDefault();
    event.dataTransfer.dropEffect = "copy";
  }
});

editorView.contentDOM.addEventListener("drop", async (event) => {
  const files = [...(event.dataTransfer?.files ?? [])].filter((file) => file.type.startsWith("image/"));
  if (files.length === 0) {
    return;
  }

  event.preventDefault();
  for (const file of files) {
    post({
      type: "imageDrop",
      base64: await blobToBase64(file),
      name: file.name
    });
  }
});

preview.addEventListener("click", (event) => {
  const image = event.target.closest("img");
  if (image) {
    lightboxImage.src = image.src;
    lightboxImage.alt = image.alt || "";
    lightboxImage.style.transform = "scale(1)";
    lightbox.classList.add("open");
    lightbox.setAttribute("aria-hidden", "false");
    return;
  }

  const anchor = event.target.closest("a");
  if (!anchor) {
    return;
  }

  const href = anchor.getAttribute("href");
  if (!href) {
    return;
  }

  if (href.startsWith("#")) {
    document.getElementById(href.slice(1))?.scrollIntoView({ behavior: "smooth" });
    return;
  }

  event.preventDefault();
  post({ type: "openLink", url: anchor.href });
});

preview.addEventListener("error", (event) => {
  const image = event.target;
  if (image instanceof HTMLImageElement) {
    post({
      type: "imageLoadFailed",
      url: image.currentSrc || image.src,
      alt: image.alt
    });
  }
}, true);

preview.addEventListener("load", (event) => {
  if (event.target instanceof HTMLImageElement) {
    scheduleAnchorRefresh();
  }
}, true);

const previewResizeObserver = new ResizeObserver(scheduleAnchorRefresh);
previewResizeObserver.observe(preview);
window.addEventListener("resize", scheduleAnchorRefresh);

let imageScale = 1;
lightbox.addEventListener("wheel", (event) => {
  event.preventDefault();
  imageScale = Math.min(6, Math.max(0.25, imageScale * (event.deltaY < 0 ? 1.12 : 0.89)));
  lightboxImage.style.transform = `scale(${imageScale})`;
}, { passive: false });

function closeLightbox() {
  lightbox.classList.remove("open");
  lightbox.setAttribute("aria-hidden", "true");
  lightboxImage.src = "";
  imageScale = 1;
}

lightboxClose.addEventListener("click", closeLightbox);
lightbox.addEventListener("click", (event) => {
  if (event.target === lightbox) {
    closeLightbox();
  }
});

document.addEventListener("keydown", (event) => {
  if (event.key === "Escape") {
    closeLightbox();
    closeToc();
  }
});

window.chrome?.webview?.addEventListener("message", (event) => {
  let message;
  try {
    message = typeof event.data === "string" ? JSON.parse(event.data) : event.data;
  } catch {
    return;
  }

  switch (message.type) {
    case "loadDocument":
      rememberCurrentScrollState();
      cancelPendingScrollRestore();
      currentPath = message.path ?? "";
      setContent(message.content ?? "");
      applyPreview(message.html ?? "", false);
      applyOutline(message.outline ?? []);
      setMode(message.mode ?? "split");
      updateEmptyState();
      restoreScrollState(currentPath);
      break;
    case "clearDocument":
      rememberCurrentScrollState();
      cancelPendingScrollRestore();
      currentPath = "";
      setContent("");
      applyPreview("", false);
      applyOutline([]);
      updateEmptyState();
      break;
    case "setPreview":
      applyPreview(message.html ?? "");
      applyOutline(message.outline ?? []);
      break;
    case "setTheme":
      setTheme(message.theme);
      break;
    case "setMode":
      setMode(message.mode);
      break;
    case "syncPreviewToSource":
      setMode("split");
      requestAnimationFrame(performPreviewToSourceSync);
      break;
    case "syncSourceToPreview":
      setMode("split");
      requestAnimationFrame(performSourceToPreviewSync);
      break;
    case "insertText":
      insertText(message.text ?? "");
      break;
    case "scrollToLine":
      scrollEditorToLine(message.line ?? 1);
      break;
    case "focusEditor":
      editorView.focus();
      break;
    case "openSearch":
      openSearchPanel(editorView);
      break;
  }
});

setTheme("light");
updateEmptyState();
post({ type: "ready" });
