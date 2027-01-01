'use strict';
let $WMS011 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Location' }],
            callback() {
                $demo.updateGridState('grdLocation', 'lblLocationCount', 'divLocationEmpty');
            }
        }
    },

    hook: {
        pageLoad() {
            syn.$w.serviceClientException = (title, message, stack) => $demo.showError(stack || message);
            syn.$l.get('txtWarehouseCode').value = syn.$r.query('warehouseCode') || '';
            syn.$l.get('txtItemCode').value = syn.$r.query('itemCode') || '';
            syn.$l.get('txtQty').value = syn.$r.query('qty') || '1';
            const channelID = syn.$r.query('channelID');
            if (window != window.parent && channelID) {
                syn.$n.rooms.connect({ window: window.parent, origin: '*', scope: channelID });
            }

            syn.$w.transactionAction('LD01');
        }
    },

    event: {
        btnConfirm_click() {
            $this.method.returnLocation(syn.uicontrols.$opengrid.getSelectedItem('grdLocation'));
        },

        grdLocation_rowDoubleClick(elID, rowIndex, row) {
            $this.method.returnLocation(row);
        }
    },

    method: {
        returnLocation(location) {
            if (location == null) {
                syn.$w.alert('로케이션을 한 개 선택하세요');
                return;
            }

            syn.$n.emit('response', { LocationCode: location.LocationCode, FreeQty: location.FreeQty });
        }
    }
};
