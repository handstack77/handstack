'use strict';
let $ERP010 = {
    config: {
        dataSource: {
            PartnerType: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'C', CodeValue: '고객' }, { CodeID: 'V', CodeValue: '공급사' }] },
            Grade: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'A', CodeValue: 'A' }, { CodeID: 'B', CodeValue: 'B' }, { CodeID: 'C', CodeValue: 'C' }] },
            UseYN: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'Y', CodeValue: '사용' }, { CodeID: 'N', CodeValue: '중지' }] }
        }
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Partner' }],
            callback() {
                $demo.updateGridState('grdPartner', 'lblPartnerCount', 'divPartnerEmpty');
            }
        },

        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Partner' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '거래처를 저장했습니다');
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

        btnAdd_click() {
            $demo.toggleEmpty('grdPartner', 'divPartnerEmpty', false);
            syn.uicontrols.$opengrid.insertRow('grdPartner', {
                PartnerCode: '', PartnerName: '', PartnerType: 'C', BizNo: '', Grade: 'C', CreditLimit: 0, Outstanding: 0, CreditRemain: 0, ContactName: '', Phone: '', Email: '', UseYN: 'Y'
            }, 'last');
        },

        btnRemove_click() {
            if (syn.uicontrols.$opengrid.getSelectedItem('grdPartner') == null) {
                syn.$w.alert('삭제할 거래처를 선택하세요');
                return;
            }

            syn.uicontrols.$opengrid.removeRow('grdPartner');
        },

        btnSave_click() {
            const changes = syn.uicontrols.$opengrid.getUpdateItems('grdPartner');
            if (changes.length == 0) {
                syn.$w.alert('변경한 거래처가 없습니다');
                return;
            }

            const invalid = changes.find((item) => item.Flag != 'D' && ($string.isNullOrEmpty(item.PartnerCode) || $string.isNullOrEmpty(item.PartnerName)));
            if (invalid) {
                syn.$w.alert('거래처 코드와 거래처명을 모두 입력하세요');
                return;
            }

            $demo.confirm(`변경한 ${changes.length}건을 저장할까요? 거래 이력이 있는 거래처는 삭제하지 않고 사용을 중지합니다.`, '거래처 저장', () => syn.$w.transactionAction('MD01'));
        },

        grdPartner_cellEditEnd(elID, rowIndex, field, oldValue, newValue, row) {
            if (field == 'PartnerCode' && row.Flag == 'R') {
                syn.$w.alert('이미 저장한 거래처 코드는 바꿀 수 없습니다. 새 거래처를 추가하세요');
                syn.uicontrols.$opengrid.setCellValue(elID, rowIndex, field, oldValue);
            }
        }
    }
};
