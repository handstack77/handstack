'use strict';
let $wms = {
    async makeLabel(values) {
        const result = await $demo.call({ functionID: 'GW01', commandType: 'W', values: values, outputs: ['Form'] });
        if (result == null) {
            return;
        }

        const bytes = new TextEncoder().encode(result[0].StandardOutput);
        syn.$l.get('imgLabel').src = `data:image/svg+xml;base64,${btoa(Array.from(bytes, (byte) => String.fromCharCode(byte)).join(''))}`;
        $wms.toggleLabel(true);
    },

    clearLabel() {
        syn.$l.get('imgLabel').removeAttribute('src');
        $wms.toggleLabel(false);
    },

    toggleLabel(isVisible) {
        syn.$l.get('divLabel').classList.toggle('hidden', isVisible == false);
        syn.$l.get('divLabelHint').classList.toggle('hidden', isVisible);
        syn.$l.get('btnPrint').disabled = isVisible == false;
    },

    printLabel() {
        const frame = document.createElement('iframe');
        frame.style.cssText = 'position:fixed;width:0;height:0;border:0';
        document.body.appendChild(frame);
        const image = frame.contentDocument.createElement('img');
        image.onload = () => {
            frame.contentWindow.onafterprint = () => frame.remove();
            frame.contentWindow.print();
        };
        image.src = syn.$l.get('imgLabel').src;
        frame.contentDocument.body.appendChild(image);
    }
};
