'use strict';
let $ACC000 = {
    hook: {
        pageLoad() {
            $acc.start(() => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdPending_rowDoubleClick(elID, rowIndex, row) {
            location.href = `/view/ACC/ACC020.html?journalNo=${encodeURIComponent(row.JournalNo)}`;
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, pending, profits] = result;
            syn.$l.get('lblOpenPeriod').textContent = summary.OpenPeriod || '모두 마감';
            ['RequestedCount', 'EventCount', 'CashAmount', 'ReceivableAmount', 'PayableAmount'].forEach((name) => {
                syn.$l.get(`lbl${name}`).textContent = $demo.number(summary[name]);
            });
            syn.uicontrols.$opengrid.setValue('grdPending', pending);
            syn.uicontrols.$opengrid.setValue('grdProfit', profits);
            $demo.updateGridState('grdPending', 'lblPendingCount', 'divPendingEmpty');
        }
    }
};
