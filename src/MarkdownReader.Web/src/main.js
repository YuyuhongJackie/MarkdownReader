import { basicSetup } from "codemirror";
import { markdown, markdownLanguage } from "@codemirror/lang-markdown";
import { languages } from "@codemirror/language-data";
import { EditorState } from "@codemirror/state";
import { EditorView, keymap } from "@codemirror/view";
import { defaultKeymap, historyKeymap, indentWithTab } from "@codemirror/commands";
import { openSearchPanel } from "@codemirror/search";
import hljs from "highlight.js/lib/common";

const app = document.getElementById("app");
const surfaceHost = document.getElementById("surface-host");
const lightbox = document.getElementById("lightbox");
const lightboxImage = document.getElementById("lightbox-image");
const lightboxClose = document.getElementById("lightbox-close");

const surfaces = new Map();
let activeSurface = null;
let currentMode = "split";

const post = (payload) => {
  window.chrome?.webview?.postMessage(JSON.stringify(payload));
};

function clamp(value, minimum, maximum) {
  return Math.min(maximum, Math.max(minimum, value));
}

function createSurfaceMarkup() {
  const wrapper = document.createElement("div");
  wrapper.className = "document-surface";
  wrapper.innerHTML = `
    <section class="editor-pane" aria-label="Markdown editor">
      <div class="editor-host"></div>
    </section>
    <div class="surface-splitter" role="separator" aria-orientation="vertical" tabindex="0"></div>
    <section class="preview-pane" aria-label="Markdown preview">
      <div class="preview-toolbar">
        <button class="toc-button" type="button" title="Table of contents" aria-expanded="false">
          <span class="toc-icon"></span>
        </button>
      </div>
      <aside class="toc-panel" aria-label="Table of contents">
        <div class="toc-title">CONTENTS</div>
        <nav class="toc-list"></nav>
      </aside>
      <div class="preview-scroll">
        <article class="markdown-body preview-content"></article>
      </div>
    </section>
  `;
  return wrapper;
}

function createSurface(path, content, html, outline) {
  const element = createSurfaceMarkup();
  const surface = {
    path,
    element,
    editorHost: element.querySelector(".editor-host"),
    splitter: element.querySelector(".surface-splitter"),
    previewPane: element.querySelector(".preview-pane"),
    preview: element.querySelector(".preview-content"),
    previewScroll: element.querySelector(".preview-scroll"),
    tocButton: element.querySelector(".toc-button"),
    tocPanel: element.querySelector(".toc-panel"),
    tocList: element.querySelector(".toc-list"),
    editorView: null,
    editorScroller: null,
    outline: [],
    outlineKey: "",
    anchors: [],
    anchorRefreshTimer: 0,
    renderTimer: 0,
    selectedSourceText: "",
    sourceHighlightTimer: 0,
    applyingHostDocument: false,
    html: null,
    resizeObserver: null,
    hasBeenActivated: false
  };

  surfaceHost.appendChild(element);
  surface.editorView = new EditorView({
    parent: surface.editorHost,
    state: EditorState.create({
      doc: content ?? "",
      extensions: createEditorExtensions(surface)
    })
  });
  surface.editorScroller = surface.editorView.scrollDOM;

  attachEditorEvents(surface);
  attachPreviewEvents(surface);
  attachSplitterEvents(surface);

  surface.resizeObserver = new ResizeObserver(() => scheduleAnchorRefresh(surface));
  surface.resizeObserver.observe(surface.preview);

  applyPreview(surface, html ?? "", false);
  applyOutline(surface, outline ?? []);
  return surface;
}

function createEditorExtensions(surface) {
  return [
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
    EditorView.updateListener.of((update) => handleEditorUpdate(surface, update))
  ];
}

function handleEditorUpdate(surface, update) {
  if (update.docChanged && !surface.applyingHostDocument) {
    post({ type: "contentChanged", content: update.state.doc.toString() });
    scheduleRenderRequest(surface);
  }

  if (update.selectionSet || update.docChanged) {
    const selection = update.state.selection.main;
    const head = selection.head;
    const line = update.state.doc.lineAt(head);
    surface.selectedSourceText = selection.empty
      ? ""
      : update.state.sliceDoc(selection.from, selection.to);
    scheduleSourceHighlight(surface);

    if (surface === activeSurface) {
      post({
        type: "selectionChanged",
        line: line.number,
        column: head - line.from + 1,
        selectedCharacters: selection.to - selection.from
      });
    }
  }
}

function scheduleRenderRequest(surface) {
  window.clearTimeout(surface.renderTimer);
  surface.renderTimer = window.setTimeout(() => {
    post({
      type: "renderRequested",
      content: surface.editorView.state.doc.toString(),
      path: surface.path
    });
  }, 140);
}

function setSurfaceContent(surface, content) {
  const nextContent = content ?? "";
  if (surface.editorView.state.doc.toString() === nextContent) {
    return false;
  }

  surface.applyingHostDocument = true;
  surface.editorView.dispatch({
    changes: {
      from: 0,
      to: surface.editorView.state.doc.length,
      insert: nextContent
    }
  });
  surface.applyingHostDocument = false;
  return true;
}

function applyPreview(surface, html, preserveScroll = true) {
  const nextHtml = html ?? "";
  if (preserveScroll && surface.html === nextHtml) {
    return;
  }

  const previousPreviewTop = surface.previewScroll.scrollTop;
  surface.preview.innerHTML = nextHtml;
  surface.html = nextHtml;

  surface.preview.querySelectorAll("h1, h2, h3, h4, h5, h6").forEach((heading, index) => {
    if (!heading.id) {
      heading.id = `heading-${index + 1}`;
    }
  });

  surface.preview.querySelectorAll("pre code").forEach((block) => {
    try {
      hljs.highlightElement(block);
    } catch {
      // A malformed language class should not block the rest of the document.
    }
  });

  if (preserveScroll) {
    requestAnimationFrame(() => {
      if (surface === activeSurface) {
        surface.previewScroll.scrollTop = previousPreviewTop;
      }
    });
  }
  scheduleAnchorRefresh(surface);
  scheduleSourceHighlight(surface);
}

function applyOutline(surface, outline) {
  const nextOutline = Array.isArray(outline) ? outline : [];
  const nextKey = JSON.stringify(nextOutline);
  if (surface.outlineKey === nextKey) {
    return;
  }

  surface.outline = nextOutline;
  surface.outlineKey = nextKey;
  surface.tocList.replaceChildren();
  for (const item of nextOutline) {
    const button = document.createElement("button");
    button.type = "button";
    button.dataset.level = String(item.level);
    button.textContent = item.text;
    button.title = item.text;
    button.addEventListener("click", () => {
      const heading = surface.preview.querySelector(`#${CSS.escape(item.id)}`);
      heading?.scrollIntoView({ behavior: "smooth", block: "start" });
      closeToc(surface);
    });
    surface.tocList.appendChild(button);
  }
  surface.tocButton.style.visibility = nextOutline.length > 0 ? "visible" : "hidden";
  scheduleAnchorRefresh(surface);
}

function normalizeSourceNeedle(source) {
  let text = (source ?? "").trim();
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

function clearSourceHighlight(surface) {
  surface.preview.querySelectorAll(".source-sync-highlight").forEach((element) => {
    const parent = element.parentNode;
    if (!parent) {
      return;
    }
    parent.replaceChild(document.createTextNode(element.textContent ?? ""), element);
    parent.normalize();
  });
  surface.preview.querySelectorAll(".source-sync-image-highlight").forEach((image) => {
    image.classList.remove("source-sync-image-highlight");
  });
}

function getPreviewTextNodes(surface) {
  const walker = document.createTreeWalker(surface.preview, NodeFilter.SHOW_TEXT, {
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

function highlightImageByAlt(surface, needle) {
  const image = [...surface.preview.querySelectorAll("img")].find(
    (candidate) => candidate.alt.replace(/\s+/g, "") === needle
  );
  if (!image) {
    return false;
  }

  image.classList.add("source-sync-image-highlight");
  if (surface === activeSurface) {
    image.scrollIntoView({ block: "nearest", behavior: "smooth" });
  }
  return true;
}

function highlightTextInPreview(surface, needle) {
  const nodes = getPreviewTextNodes(surface);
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

  if (surface === activeSurface) {
    firstHighlight?.scrollIntoView({ block: "nearest", behavior: "smooth" });
  }
  return firstHighlight !== null;
}

function updateSourceHighlight(surface) {
  clearSourceHighlight(surface);
  const needle = normalizeSourceNeedle(surface.selectedSourceText);
  if (!needle) {
    return;
  }
  if (!highlightImageByAlt(surface, needle)) {
    highlightTextInPreview(surface, needle);
  }
}

function scheduleSourceHighlight(surface) {
  window.clearTimeout(surface.sourceHighlightTimer);
  if (!surface.selectedSourceText) {
    clearSourceHighlight(surface);
    return;
  }

  surface.sourceHighlightTimer = window.setTimeout(() => {
    if (surface === activeSurface && currentMode !== "editor") {
      updateSourceHighlight(surface);
    }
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
  currentMode = ["editor", "split", "preview", "reading"].includes(mode) ? mode : "split";
  app.dataset.mode = currentMode;
  if (!activeSurface) {
    return;
  }

  const surface = activeSurface;
  requestAnimationFrame(() => {
    surface.editorView.requestMeasure();
    if (currentMode === "split") {
      refreshSyncAnchors(surface);
      scheduleSourceHighlight(surface);
    }
  });
}

function insertText(text) {
  if (!activeSurface) {
    return;
  }
  const surface = activeSurface;
  const selection = surface.editorView.state.selection.main;
  surface.editorView.dispatch({
    changes: { from: selection.from, to: selection.to, insert: text },
    selection: { anchor: selection.from + text.length }
  });
  surface.editorView.focus();
}

function scrollEditorToLine(lineNumber) {
  if (!activeSurface) {
    return;
  }
  const surface = activeSurface;
  const state = surface.editorView.state;
  const line = state.doc.line(clamp(lineNumber, 1, state.doc.lines));
  surface.editorView.dispatch({
    selection: { anchor: line.from },
    effects: EditorView.scrollIntoView(line.from, { y: "center" })
  });
  surface.editorView.focus();
}

function scheduleAnchorRefresh(surface) {
  if (!surface) {
    return;
  }
  window.clearTimeout(surface.anchorRefreshTimer);
  surface.anchorRefreshTimer = window.setTimeout(() => refreshSyncAnchors(surface), 70);
}

function refreshSyncAnchors(surface) {
  if (!surface || surface !== activeSurface || currentMode !== "split") {
    if (surface) {
      surface.anchors = [];
    }
    return;
  }

  const previewBounds = surface.previewScroll.getBoundingClientRect();
  const anchors = [];
  for (const item of surface.outline) {
    const heading = surface.preview.querySelector(`#${CSS.escape(item.id)}`);
    if (!heading) {
      continue;
    }

    const previewTop = heading.getBoundingClientRect().top - previewBounds.top + surface.previewScroll.scrollTop;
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

  const finalLine = Math.max(1, surface.editorView.state.doc.lines);
  const finalTop = Math.max(0, surface.previewScroll.scrollHeight - surface.previewScroll.clientHeight);
  const last = unique.at(-1);
  if (!last || last.line < finalLine) {
    unique.push({ line: finalLine, previewTop: finalTop });
  } else {
    last.previewTop = finalTop;
  }

  surface.anchors = unique;
}

function interpolate(value, inputStart, inputEnd, outputStart, outputEnd) {
  if (inputEnd <= inputStart) {
    return outputEnd;
  }
  const progress = clamp((value - inputStart) / (inputEnd - inputStart), 0, 1);
  return outputStart + ((outputEnd - outputStart) * progress);
}

function lineAtEditorViewport(surface) {
  const block = surface.editorView.lineBlockAtHeight(surface.editorScroller.scrollTop + 8);
  return surface.editorView.state.doc.lineAt(block.from).number;
}

function previewOffsetForLine(surface, lineNumber) {
  if (surface.anchors.length < 2) {
    const sourceMax = surface.editorScroller.scrollHeight - surface.editorScroller.clientHeight;
    const targetMax = surface.previewScroll.scrollHeight - surface.previewScroll.clientHeight;
    return sourceMax > 0 && targetMax > 0
      ? (surface.editorScroller.scrollTop / sourceMax) * targetMax
      : 0;
  }

  for (let index = 0; index < surface.anchors.length - 1; index++) {
    const current = surface.anchors[index];
    const next = surface.anchors[index + 1];
    if (lineNumber <= next.line) {
      return interpolate(lineNumber, current.line, next.line, current.previewTop, next.previewTop);
    }
  }
  return surface.anchors.at(-1).previewTop;
}

function sourceLineForPreviewOffset(surface, previewTop) {
  if (surface.anchors.length < 2) {
    const targetMax = surface.previewScroll.scrollHeight - surface.previewScroll.clientHeight;
    return targetMax > 0
      ? 1 + ((previewTop / targetMax) * Math.max(0, surface.editorView.state.doc.lines - 1))
      : 1;
  }

  for (let index = 0; index < surface.anchors.length - 1; index++) {
    const current = surface.anchors[index];
    const next = surface.anchors[index + 1];
    if (previewTop <= next.previewTop) {
      return interpolate(previewTop, current.previewTop, next.previewTop, current.line, next.line);
    }
  }
  return surface.editorView.state.doc.lines;
}

function editorOffsetForLine(surface, lineNumber) {
  const state = surface.editorView.state;
  const line = state.doc.line(clamp(Math.round(lineNumber), 1, state.doc.lines));
  return Math.max(0, surface.editorView.lineBlockAt(line.from).top - 8);
}

function performPreviewToSourceSync() {
  if (!activeSurface) {
    return;
  }
  const surface = activeSurface;
  refreshSyncAnchors(surface);
  const lineNumber = sourceLineForPreviewOffset(surface, surface.previewScroll.scrollTop);
  surface.editorScroller.scrollTop = clamp(
    editorOffsetForLine(surface, lineNumber),
    0,
    Math.max(0, surface.editorScroller.scrollHeight - surface.editorScroller.clientHeight)
  );
}

function performSourceToPreviewSync() {
  if (!activeSurface) {
    return;
  }
  const surface = activeSurface;
  refreshSyncAnchors(surface);
  surface.previewScroll.scrollTop = clamp(
    previewOffsetForLine(surface, lineAtEditorViewport(surface)),
    0,
    Math.max(0, surface.previewScroll.scrollHeight - surface.previewScroll.clientHeight)
  );
}

function startResize(surface, event) {
  if (event.button !== 0) {
    return;
  }

  event.preventDefault();
  document.body.classList.add("resizing");
  const bounds = app.getBoundingClientRect();
  const onMove = (moveEvent) => {
    const ratio = clamp((moveEvent.clientX - bounds.left) / bounds.width, 0.24, 0.76);
    document.documentElement.style.setProperty("--editor-width", `${Math.round(ratio * 100)}%`);
    scheduleAnchorRefresh(surface);
  };
  const onUp = () => {
    document.body.classList.remove("resizing");
    window.removeEventListener("pointermove", onMove);
    window.removeEventListener("pointerup", onUp);
    surface.editorView.requestMeasure();
    refreshSyncAnchors(surface);
  };

  window.addEventListener("pointermove", onMove);
  window.addEventListener("pointerup", onUp);
}

function attachSplitterEvents(surface) {
  surface.splitter.addEventListener("pointerdown", (event) => startResize(surface, event));
  surface.splitter.addEventListener("keydown", (event) => {
    if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") {
      return;
    }

    const current = Number.parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--editor-width")) || 50;
    document.documentElement.style.setProperty(
      "--editor-width",
      `${clamp(current + (event.key === "ArrowLeft" ? -2 : 2), 24, 76)}%`
    );
    scheduleAnchorRefresh(surface);
    event.preventDefault();
  });
}

function openToc(surface) {
  surface.tocPanel.classList.add("open");
  surface.tocButton.setAttribute("aria-expanded", "true");
}

function closeToc(surface) {
  surface.tocPanel.classList.remove("open");
  surface.tocButton.setAttribute("aria-expanded", "false");
}

function blobToBase64(blob) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result).split(",", 2)[1]);
    reader.onerror = reject;
    reader.readAsDataURL(blob);
  });
}

function attachEditorEvents(surface) {
  const contentDOM = surface.editorView.contentDOM;
  contentDOM.addEventListener("paste", async (event) => {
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

  contentDOM.addEventListener("dragover", (event) => {
    if ([...(event.dataTransfer?.items ?? [])].some((item) => item.kind === "file")) {
      event.preventDefault();
      event.dataTransfer.dropEffect = "copy";
    }
  });

  contentDOM.addEventListener("drop", async (event) => {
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
}

function attachPreviewEvents(surface) {
  surface.tocButton.addEventListener("click", () => {
    if (surface.tocPanel.classList.contains("open")) {
      closeToc(surface);
    } else {
      openToc(surface);
    }
  });

  surface.preview.addEventListener("click", (event) => {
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
      surface.preview.querySelector(`#${CSS.escape(href.slice(1))}`)?.scrollIntoView({ behavior: "smooth" });
      return;
    }

    event.preventDefault();
    post({ type: "openLink", url: anchor.href });
  });

  surface.preview.addEventListener("error", (event) => {
    const image = event.target;
    if (image instanceof HTMLImageElement) {
      post({
        type: "imageLoadFailed",
        url: image.currentSrc || image.src,
        alt: image.alt
      });
    }
  }, true);

  surface.preview.addEventListener("load", (event) => {
    if (event.target instanceof HTMLImageElement) {
      scheduleAnchorRefresh(surface);
    }
  }, true);
}

function activateSurface(surface, mode) {
  if (activeSurface && activeSurface !== surface) {
    activeSurface.element.classList.remove("active");
    closeToc(activeSurface);
  } else if (activeSurface === surface) {
    setMode(mode ?? currentMode);
    return;
  }

  activeSurface = surface;
  const firstActivation = !surface.hasBeenActivated;
  surface.hasBeenActivated = true;
  surface.element.classList.add("active");
  app.dataset.empty = "false";
  setMode(mode ?? "split");
  requestAnimationFrame(() => {
    if (firstActivation) {
      surface.editorScroller.scrollTop = 0;
      surface.previewScroll.scrollTop = 0;
    }
    surface.editorView.requestMeasure();
    if (firstActivation) {
      requestAnimationFrame(() => {
        surface.editorScroller.scrollTop = 0;
        surface.previewScroll.scrollTop = 0;
      });
    }
    if (surface === activeSurface) {
      refreshSyncAnchors(surface);
      scheduleSourceHighlight(surface);
    }
  });
}

function loadDocument(message) {
  const path = message.path ?? "";
  let surface = surfaces.get(path);
  if (!surface) {
    surface = createSurface(
      path,
      message.content ?? "",
      message.html ?? "",
      message.outline ?? []
    );
    surfaces.set(path, surface);
  } else {
    setSurfaceContent(surface, message.content ?? "");
    applyPreview(surface, message.html ?? "", true);
    applyOutline(surface, message.outline ?? []);
  }
  activateSurface(surface, message.mode ?? "split");
}

function destroySurface(surface) {
  window.clearTimeout(surface.renderTimer);
  window.clearTimeout(surface.anchorRefreshTimer);
  window.clearTimeout(surface.sourceHighlightTimer);
  surface.resizeObserver?.disconnect();
  surface.editorView.destroy();
  surface.element.remove();
  surfaces.delete(surface.path);
}

function closeDocument(path) {
  const surface = surfaces.get(path);
  if (!surface) {
    return;
  }
  if (surface === activeSurface) {
    activeSurface = null;
    app.dataset.empty = "true";
  }
  destroySurface(surface);
}

function clearAllSurfaces() {
  for (const surface of [...surfaces.values()]) {
    destroySurface(surface);
  }
  activeSurface = null;
  app.dataset.empty = "true";
}

let imageScale = 1;
lightbox.addEventListener("wheel", (event) => {
  event.preventDefault();
  imageScale = clamp(imageScale * (event.deltaY < 0 ? 1.12 : 0.89), 0.25, 6);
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
    if (activeSurface) {
      closeToc(activeSurface);
    }
  }
});

window.addEventListener("resize", () => scheduleAnchorRefresh(activeSurface));

window.chrome?.webview?.addEventListener("message", (event) => {
  let message;
  try {
    message = typeof event.data === "string" ? JSON.parse(event.data) : event.data;
  } catch {
    return;
  }

  switch (message.type) {
    case "loadDocument":
      loadDocument(message);
      break;
    case "clearDocument":
      clearAllSurfaces();
      break;
    case "closeDocument":
      closeDocument(message.path ?? "");
      break;
    case "setPreview":
      if (message.path) {
        const surface = surfaces.get(message.path);
        if (surface) {
          applyPreview(surface, message.html ?? "", true);
          applyOutline(surface, message.outline ?? []);
        }
      } else if (activeSurface) {
        applyPreview(activeSurface, message.html ?? "", true);
        applyOutline(activeSurface, message.outline ?? []);
      }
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
      activeSurface?.editorView.focus();
      break;
    case "openSearch":
      if (activeSurface) {
        openSearchPanel(activeSurface.editorView);
      }
      break;
  }
});

setTheme("light");
app.dataset.empty = "true";
post({ type: "ready" });
