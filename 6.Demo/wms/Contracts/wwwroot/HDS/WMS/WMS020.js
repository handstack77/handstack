'use strict';
let $WMS020 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Inbound' }],
            callback() {
                $demo.updateGridState('grdInbound', 'lblInboundCount', 'divInboundEmpty');
                syn.$l.get('btnOpen').disabled = true;
            }
        },

        MD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }, { type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                const count = Number(syn.$l.get('txtEventCount').value);
                syn.$w.notify(count > 0 ? 'success' : 'information', count > 0 ? `업무 이벤트 ${count}건을 반영했습니다` : '새 업무 이벤트가 없습니다');
                syn.$l.get('txtBaseLogID').value = '';
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('wms', () => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnSync_click() {
            syn.$w.transactionAction('MD01');
        },

        btnOpen_click() {
            $this.method.openInbound(syn.uicontrols.$opengrid.getSelectedItem('grdInbound'));
        },

        grdInbound_rowClick() {
            syn.$l.get('btnOpen').disabled = false;
        },

        grdInbound_rowDoubleClick(elID, rowIndex, row) {
            $this.method.openInbound(row);
        }
    },

    method: {
        openInbound(inbound) {
            location.href = `/view/WMS/WMS021.html?inboundNo=${encodeURIComponent(inbound.InboundNo)}`;
        }
    }
};
