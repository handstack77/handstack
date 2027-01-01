'use strict';
let $DMO010 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Item' }],
            callback() {
                $demo.updateGridState('grdItem', 'lblItemCount', 'divItemEmpty');
            }
        }
    },

    hook: {
        pageLoad() {
            syn.$w.serviceClientException = (title, message, stack) => $demo.showError(stack || message);
            syn.$l.get('txtItemType').value = syn.$r.query('itemType') || '';
            const channelID = syn.$r.query('channelID');
            if (window != window.parent && channelID) {
                syn.$n.rooms.connect({ window: window.parent, origin: '*', scope: channelID });
            }

            syn.$w.transactionAction('LD01');
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnConfirm_click() {
            $this.method.returnItem(syn.uicontrols.$opengrid.getSelectedItem('grdItem'));
        },

        grdItem_rowDoubleClick(elID, rowIndex, row) {
            $this.method.returnItem(row);
        }
    },

    method: {
        returnItem(item) {
            if (item == null) {
                syn.$w.alert('품목을 한 개 선택하세요');
                return;
            }

            syn.$n.emit('response', { ItemCode: item.ItemCode, ItemName: item.ItemName, SalesPrice: item.SalesPrice });
        }
    }
};
