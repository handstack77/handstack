'use strict';
let $ACC010 = {
    config: {
        dataSource: {
            AccountType: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'ASSET', CodeValue: '자산' }, { CodeID: 'LIABILITY', CodeValue: '부채' }, { CodeID: 'EQUITY', CodeValue: '자본' }, { CodeID: 'REVENUE', CodeValue: '수익' }, { CodeID: 'EXPENSE', CodeValue: '비용' }] },
            StatementGroup: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'CURRENT_ASSET', CodeValue: '유동자산' }, { CodeID: 'FIXED_ASSET', CodeValue: '비유동자산' }, { CodeID: 'LIABILITY', CodeValue: '부채' }, { CodeID: 'EQUITY', CodeValue: '자본' }, { CodeID: 'SALES', CodeValue: '매출액' }, { CodeID: 'COGS', CodeValue: '매출원가' }, { CodeID: 'SGA', CodeValue: '판매비와관리비' }] },
            PartnerYN: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'Y', CodeValue: '필수' }, { CodeID: 'N', CodeValue: '선택' }] },
            UseYN: { CodeColumnID: 'CodeID', ValueColumnID: 'CodeValue', DataSource: [{ CodeID: 'Y', CodeValue: '사용' }, { CodeID: 'N', CodeValue: '중지' }] }
        }
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Account' }],
            callback() {
                $demo.updateGridState('grdAccount', 'lblAccountCount', 'divAccountEmpty');
            }
        },

        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Account' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '계정과목을 저장했습니다');
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $acc.start(() => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnAdd_click() {
            $demo.toggleEmpty('grdAccount', 'divAccountEmpty', false);
            syn.uicontrols.$opengrid.insertRow('grdAccount', { AccountCode: '', AccountName: '', AccountType: 'EXPENSE', StatementGroup: 'SGA', PartnerYN: 'N', UseYN: 'Y', LineCount: 0 }, 'last');
        },

        btnRemove_click() {
            if (syn.uicontrols.$opengrid.getSelectedItem('grdAccount') == null) {
                syn.$w.alert('삭제할 계정과목을 선택하세요');
                return;
            }

            syn.uicontrols.$opengrid.removeRow('grdAccount');
        },

        btnSave_click() {
            const changes = syn.uicontrols.$opengrid.getUpdateItems('grdAccount');
            if (changes.length == 0) {
                syn.$w.alert('변경한 계정과목이 없습니다');
                return;
            }

            if (changes.some((item) => item.Flag != 'D' && (/^[0-9]{4}$/.test(item.AccountCode) == false || $string.isNullOrEmpty(item.AccountName)))) {
                syn.$w.alert('계정 코드는 숫자 네 자리로, 계정과목은 빈칸 없이 입력하세요');
                return;
            }

            $demo.confirm(`변경한 ${changes.length}건을 저장할까요? 전표에 쓴 계정과목은 삭제하지 않고 사용을 중지합니다.`, '계정과목 저장', () => syn.$w.transactionAction('MD01'));
        },

        grdAccount_cellEditEnd(elID, rowIndex, field, oldValue, newValue, row) {
            if (field == 'AccountCode' && row.Flag == 'R') {
                syn.$w.alert('이미 저장한 계정 코드는 바꿀 수 없습니다. 새 계정과목을 추가하세요');
                syn.uicontrols.$opengrid.setCellValue(elID, rowIndex, field, oldValue);
            }
        }
    }
};
