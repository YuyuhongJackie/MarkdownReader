import hljs from "highlight.js/lib/common";

window.hljs = hljs;
document.querySelectorAll("pre code").forEach((block) => {
  try {
    hljs.highlightElement(block);
  } catch {
    // Ignore unknown language names in exported documents.
  }
});
