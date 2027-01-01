'use strict';
let $ERP020 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Item' }],
            callback() {
                $erp.updateGridState('grdItem', 'lblItemCount', 'divItemEmpty');
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Ledger' }]
        },

        MD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '실사 수량으로 재고를 조정했습니다');
                syn.$l.get('txtRemark').value = '';
                syn.$w.transactionAction('LD01');
                syn.$w.transactionAction('LD02');
            }
        }
    },

    hook: {
        pageLoad() {
            $erp.start('erp', () => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnExport_click() {
            syn.uicontrols.$auigrid.exportFile('grdItem', { fileName: 'erp-stock.xlsx', exceptHiddenColumn: true });
        },

        grdItem_cellClick({ item: row }) {
            syn.$l.get('txtItemCode').value = row.ItemCode;
            syn.$l.get('txtCountedQty').value = row.OnHand;
            syn.$l.get('lblLedgerItem').textContent = `${row.ItemCode} ${row.ItemName}`;
            syn.$w.transactionAction('LD02');
        },

        btnAdjust_click() {
            const itemCode = syn.$l.get('txtItemCode').value;
            const countedQty = Number(syn.$l.get('txtCountedQty').value);
            if (itemCode == '') {
                syn.$w.alert('왼쪽 목록에서 품목을 먼저 선택하세요');
                return;
            }

            if (syn.$l.get('txtCountedQty').value == '' || Number.isInteger(countedQty) == false || countedQty < 0) {
                syn.$w.alert('실사 수량은 0 이상의 정수로 입력하세요');
                return;
            }

            $erp.confirm(`${itemCode}의 현재고를 ${countedQty}(으)로 맞출까요?`, '재고 조정', () => syn.$w.transactionAction('MD01'));
        }
    }
};
