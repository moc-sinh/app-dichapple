// A chat box written with Lexical, Meta's own editor: the one on Messenger's page. Bundled to editor.js by the web check.
import { $createParagraphNode, $createTextNode, $getRoot, createEditor } from "lexical";
import { registerRichText } from "@lexical/rich-text";

const element = document.getElementById("messenger");
const editor = createEditor({ namespace: "check", onError(error) { document.title = "editor: " + error; } });
editor.setRootElement(element);
registerRichText(editor);
editor.update(() => {
  const root = $getRoot().clear();
  for (const line of ["Bên em gửi báo giá chiều nay nhé.", "Giá 2.500 USD một tấn."]) {
    root.append($createParagraphNode().append($createTextNode(line)));
  }
}, { discrete: true });
