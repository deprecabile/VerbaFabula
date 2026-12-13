// Keep the pairing identifier in the browser. The HTTP listener never receives it.
if (/^#pair=[0-9a-f]{12}$/i.test(location.hash)) {
    for (const link of document.querySelectorAll("a.continue")) link.hash = location.hash;
}
