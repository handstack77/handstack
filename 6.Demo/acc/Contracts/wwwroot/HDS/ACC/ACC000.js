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

        grdPending_cellDoubleClick({ item: row }) {
            location.href = `/view/ACC/ACC020.html?journalNo=${encodeURIComponent(row.JournalNo)}`;
        }
    },

    method: {
        async load() {
            const result = await $acc.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, pending, profits] = result;
            syn.$l.get('lblOpenPeriod').textContent = summary.OpenPeriod || '모두 마감';
            ['RequestedCount', 'EventCount', 'CashAmount', 'ReceivableAmount', 'PayableAmount'].forEach((name) => {
                syn.$l.get(`lbl${name}`).textContent = $acc.number(summary[name]);
            });
            syn.uicontrols.$auigrid.setValue('grdPending', pending);
            syn.uicontrols.$auigrid.setValue('grdProfit', profits);
            $acc.updateGridState('grdPending', 'lblPendingCount', 'divPendingEmpty');
        }
    }
};
