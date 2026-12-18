// Display-only. Never use a display label for permissions, identity or API requests.
const CreatorName = (() => {
  const clean = value => String(value ?? "").trim().replace(/^@/, "");
  const is = (display, login) => clean(login || display).toLowerCase() === "beg1nnner";
  const label = () => window.I18N_LANG === "en" ? "Creator" : "создатель";
  const gold = "#FFD35A";
  function escape(value) {
    return String(value ?? "").replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
  }
  function html(display, login) {
    if (!is(display,login)) return escape(display);
    const prefix = String(display ?? "").trim().startsWith("@") ? "@" : "";
    return '<bdi data-noi18n class="b1-author">'+prefix+'Beg1nnner<wbr><em class="b1-role">'+label()+'</em></bdi>';
  }
  // Apply only to a known name field within a plain text label.
  function mark(el, display, login, last=false) {
    if (!el || !display || !is(display,login)) return;
    const value=el.textContent;
    const i=last ? value.lastIndexOf(display) : value.indexOf(display);
    if (i<0) return;
    el.innerHTML=escape(value.slice(0,i))+html(display,login)+escape(value.slice(i+display.length));
  }
  // Only for plain system labels, never chat message bodies, URLs or editable fields.
  function systemText(text) {
    return escape(text).replace(/(^|[\s(:=,«])(@?beg1nnner)(?=$|[\s):,;»!?]|\.(?:\s|$))/gi,
      (_,before,nick)=>before+html(nick));
  }
  const css = document.createElement("style");
  css.textContent = `
    html body bdi.b1-author {color:#ffd35a!important;-webkit-text-fill-color:#ffd35a!important;font-weight:800!important;font-style:normal;text-transform:none!important;letter-spacing:normal;text-shadow:0 1px 2px #271900,0 0 5px #31200099;white-space:normal;overflow-wrap:normal}
    html body bdi.b1-author em.b1-role {display:inline-block!important;vertical-align:.12em!important;margin-left:.45em;padding:.16em .5em;border:1px solid #e8ad417a;border-radius:.54em;color:#ffdc79!important;-webkit-text-fill-color:#ffdc79!important;background:#38290e!important;font:700 .72em/1.12 "Geist","Segoe UI",sans-serif!important;text-transform:none!important;letter-spacing:.015em!important;text-shadow:none!important;white-space:nowrap!important}
    html body .head.b1-head {flex-wrap:wrap;row-gap:.2em}
    html body .head.b1-head .name {filter:none!important;min-width:0;white-space:normal!important}
    .qrow .who:has(.b1-author),.nm-t b:has(.b1-author),#who:has(.b1-author),.dq small:has(.b1-author),#toplist .nm:has(.b1-author) {white-space:normal!important;overflow:visible!important;line-height:1.35!important}
    .qrow .who:has(.b1-author) .av {display:none}
    #who:has(.b1-author){opacity:1!important}
    html body.t-light bdi.b1-author,html[data-theme="light"] body bdi.b1-author{color:#946000!important;-webkit-text-fill-color:#946000!important;text-shadow:none}
  `;
  document.head.appendChild(css);
  return Object.freeze({is, label, gold, html, mark, systemText});
})();
