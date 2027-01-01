'use strict';
let $ACC011 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Account' }],
            callback() {
                $demo.updateGridState('grdAccount', 'lblAccountCount', 'divAccountEmpty');
            }
        }
    },

    hook: {
        pageLoad() {
            syn.$w.serviceClientException = (title, message, stack) => $demo.showError(stack || message);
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
            $this.method.returnAccount(syn.uicontrols.$opengrid.getSelectedItem('grdAccount'));
        },

        grdAccount_rowDoubleClick(elID, rowIndex, row) {
            $this.method.returnAccount(row);
        }
    },

    method: {
        returnAccount(account) {
            if (account == null) {
                syn.$w.alert('계정과목을 한 개 선택하세요');
                return;
            }

            syn.$n.emit('response', { AccountCode: account.AccountCode, AccountName: account.AccountName });
        }
    }
};
