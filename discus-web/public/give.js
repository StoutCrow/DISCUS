// Hands a file to the person. The file is made on the first tap and shared on a second one, because iOS only
// lets a share open straight from a tap.
export function offerFile(h, label, make) {
  const box = h("div");
  const button = h("button", { type: "button", className: "quiet wide" }, label);
  button.onclick = async () => {
    button.disabled = true;
    try {
      const file = await make();
      const link = h("a", { className: "quiet button wide", href: URL.createObjectURL(file), download: file.name }, `Save ${file.name}`);
      if (navigator.canShare?.({ files: [file] })) {
        link.textContent = `Share ${file.name}`;
        link.onclick = e => { e.preventDefault(); navigator.share({ files: [file] }).catch(() => {}); };
      }
      box.replaceChildren(link);
    } catch (e) {
      button.disabled = false;
      box.replaceChildren(button, h("p", { className: "muted", role: "alert" }, e.message));
    }
  };
  box.append(button);
  return box;
}
