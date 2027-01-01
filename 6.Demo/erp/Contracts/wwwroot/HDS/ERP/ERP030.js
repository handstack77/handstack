'use strict';
let $ERP030 = {
    prop: {
        order: null
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Order' }],
            callback() {
                $demo.updateGridState('grdOrder', 'lblOrderCount', 'divOrderEmpty');
                $this.method.selectOrder(null);
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'OrderLine' }]
        },

        UW01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '수주를 확정했습니다');
                syn.$w.transactionAction('LD01');
            }
        },

        UW02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '출하하고 재고를 차감했습니다');
                syn.$w.transactionAction('LD01');
            }
        },

        UD03: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '수주를 취소했습니다');
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('erp', () => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnNew_click() {
            location.href = '/view/ERP/ERP031.html';
        },

        btnEdit_click() {
            $this.method.openOrder($this.prop.order);
        },

        grdOrder_rowClick(elID, rowIndex, row) {
            $this.method.selectOrder(row);
        },

        grdOrder_rowDoubleClick(elID, rowIndex, row) {
            $this.method.openOrder(row);
        },

        btnConfirm_click() {
            const order = $this.prop.order;
            $demo.confirm(`${order.OrderNo} 수주를 확정할까요? 확정하면 품목을 수정할 수 없습니다.`, '수주 확정', () => $this.method.runWorkflow('UW01'));
        },

        btnShip_click() {
            const order = $this.prop.order;
            $demo.confirm(`${order.OrderNo} 수주를 출하하고 재고를 차감할까요? 출하한 수주는 취소할 수 없습니다.`, '출하', () => $this.method.runWorkflow('UW02'));
        },

        btnCancel_click() {
            const order = $this.prop.order;
            $demo.confirm(`${order.OrderNo} 수주를 취소할까요?`, '수주 취소', () => syn.$w.transactionAction('UD03'));
        }
    },

    method: {
        runWorkflow(functionID) {
            syn.$w.transactionAction(functionID, { commandType: 'W', endpoint: 'workflow' });
        },

        openOrder(order) {
            location.href = `/view/ERP/ERP031.html?orderNo=${encodeURIComponent(order.OrderNo)}`;
        },

        selectOrder(order) {
            $this.prop.order = order;
            const status = order ? order.Status : '';
            syn.$l.get('txtOrderNo').value = order ? order.OrderNo : '';
            syn.$l.get('lblOrderNo').textContent = order ? `${order.OrderNo} ${order.PartnerName}` : '수주를 선택하세요';
            syn.$l.get('btnEdit').disabled = status != 'DRAFT';
            syn.$l.get('btnConfirm').disabled = status != 'DRAFT';
            syn.$l.get('btnShip').disabled = status != 'CONFIRMED';
            syn.$l.get('btnCancel').disabled = ['DRAFT', 'CONFIRMED'].includes(status) == false;
            if (order) {
                syn.$w.transactionAction('LD02');
            }
            else {
                syn.uicontrols.$opengrid.clear('grdOrderLine');
            }
        }
    }
};
