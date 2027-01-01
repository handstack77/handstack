'use strict';
let $ERP040 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Suggestion' }],
            callback() {
                $demo.updateGridState('grdSuggestion', 'lblSuggestionCount', 'divSuggestionEmpty');
                syn.$l.get('btnOrder').disabled = syn.uicontrols.$opengrid.countRows('grdSuggestion') == 0;
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Purchase' }],
            callback() {
                $demo.updateGridState('grdPurchase', 'lblPurchaseCount', 'divPurchaseEmpty');
                $this.method.selectPurchase(null);
            }
        },

        LD03: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'PurchaseLine' }]
        },

        MD01: {
            inputs: [
                { type: 'Row', dataFieldID: 'MainForm' },
                { type: 'List', dataFieldID: 'Suggestion' },
                { type: 'Row', dataFieldID: 'MainForm' }
            ],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', `발주 묶음 ${syn.$l.get('txtBatchNo').value}을(를) 공급사별로 등록했습니다`);
                syn.$l.get('txtBatchNo').value = '';
                $this.method.load();
            }
        },

        UD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '입고하고 재고를 늘렸습니다');
                $this.method.load();
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('erp', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        btnOrder_click() {
            const items = syn.uicontrols.$opengrid.getGridData('grdSuggestion').filter((item) => $string.toBoolean(item.SelectYN) == true);
            if (items.length == 0) {
                syn.$w.alert('발주할 품목을 선택하세요');
                return;
            }

            const invalid = items.find((item) => Number.isInteger(Number(item.Qty)) == false || Number(item.Qty) <= 0);
            if (invalid) {
                syn.$w.alert(`${invalid.ItemName}의 발주 수량은 1 이상으로 입력하세요`);
                return;
            }

            $demo.confirm(`선택한 ${items.length}개 품목을 공급사별로 나누어 발주할까요?`, '구매 발주', () => syn.$w.transactionAction('MD01'));
        },

        grdPurchase_rowClick(elID, rowIndex, row) {
            $this.method.selectPurchase(row);
        },

        btnReceive_click() {
            $demo.confirm(`${syn.$l.get('txtPurchaseNo').value} 발주를 입고 처리할까요? 입고하면 되돌릴 수 없습니다.`, '입고 처리', () => syn.$w.transactionAction('UD01'));
        }
    },

    method: {
        load() {
            syn.$w.transactionAction('LD01');
            syn.$w.transactionAction('LD02');
        },

        selectPurchase(purchase) {
            syn.$l.get('txtPurchaseNo').value = purchase ? purchase.PurchaseNo : '';
            syn.$l.get('lblPurchaseNo').textContent = purchase ? purchase.PurchaseNo : '발주를 선택하세요';
            syn.$l.get('btnReceive').disabled = purchase == null || purchase.Status != 'ORDERED';
            if (purchase) {
                syn.$w.transactionAction('LD03');
            }
            else {
                syn.uicontrols.$opengrid.clear('grdPurchaseLine');
            }
        }
    }
};
