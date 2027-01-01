'use strict';
let $ACC030 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Event' }],
            callback() {
                $acc.updateGridState('grdEvent', 'lblEventCount', 'divEventEmpty');
                syn.$l.get('lblDocNo').textContent = '업무 문서를 선택하세요';
                syn.uicontrols.$auigrid.clear('grdPreview');
            }
        },

        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Event' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '작성 상태의 전표를 만들었습니다. 전표·승인 화면에서 승인을 요청하세요');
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
        btnRefresh_click() {
            syn.$w.transactionAction('LD01');
        },

        btnSelectAll_click() {
            syn.uicontrols.$auigrid.getGridData('grdEvent').forEach((item, rowIndex) => syn.uicontrols.$auigrid.updateRow('grdEvent', { SelectYN: 1 }, rowIndex));
        },

        btnCreate_click() {
            const count = syn.uicontrols.$auigrid.getGridData('grdEvent').filter((item) => $string.toBoolean(item.SelectYN) == true).length;
            if (count == 0) {
                syn.$w.alert('전표로 만들 업무 문서를 선택하세요');
                return;
            }

            $acc.confirm(`선택한 ${count}개 문서를 전표로 만들까요?`, '자동 전표', () => syn.$w.transactionAction('MD01'));
        },

        async grdEvent_cellClick({ item: row }) {
            const [lines] = await $acc.call({ functionID: 'LD02', values: { EventType: row.EventType, DocNo: row.DocNo, EventDate: row.EventDate }, outputs: ['Grid'], noProgress: true }) || [];
            if (lines) {
                syn.$l.get('lblDocNo').textContent = `${row.EventName} ${row.DocNo}`;
                syn.uicontrols.$auigrid.setValue('grdPreview', lines);
            }
        }
    }
};
