'use strict';
let $WMS040 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Job' }],
            callback() {
                $demo.updateGridState('grdJob', 'lblJobCount', 'divJobEmpty');
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Event' }],
            callback() {
                $demo.updateGridState('grdEvent', 'lblEventCount', 'divEventEmpty');
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('wms', () => $this.method.load());
        }
    },

    event: {
        btnSearch_click() {
            $this.method.load();
        }
    },

    method: {
        load() {
            syn.$w.transactionAction('LD01');
            syn.$w.transactionAction('LD02');
        }
    }
};
