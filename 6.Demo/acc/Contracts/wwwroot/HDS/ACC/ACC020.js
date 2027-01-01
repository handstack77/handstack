'use strict';
let $ACC020 = {
    prop: {
        journal: null,
        openNo: ''
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Journal' }],
            callback() {
                $acc.updateGridState('grdJournal', 'lblJournalCount', 'divJournalEmpty');
                const journal = syn.uicontrols.$auigrid.getGridData('grdJournal').find((item) => item.JournalNo == $this.prop.openNo);
                $this.method.selectJournal(journal || null);
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'JournalLine' }, { type: 'Grid', dataFieldID: 'History' }]
        },

        DD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '전표를 삭제했습니다');
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $this.prop.openNo = syn.$r.query('journalNo') || '';
            $acc.start(() => syn.$w.transactionAction('LD01'));
        }
    },

    event: {
        btnSearch_click() {
            syn.$w.transactionAction('LD01');
        },

        btnNew_click() {
            location.href = '/view/ACC/ACC021.html';
        },

        btnExport_click() {
            syn.uicontrols.$auigrid.exportFile('grdJournal', { fileName: 'acc-journal.xlsx', exceptHiddenColumn: true });
        },

        btnEdit_click() {
            $this.method.openJournal($this.prop.journal);
        },

        grdJournal_cellClick({ item: row }) {
            $this.method.selectJournal(row);
        },

        grdJournal_cellDoubleClick({ item: row }) {
            $this.method.openJournal(row);
        },

        btnDelete_click() {
            $acc.confirm(`${$this.prop.journal.JournalNo} 전표를 삭제할까요? 업무 문서로 만든 전표는 자동 전표 화면에 다시 나타납니다.`, '전표 삭제', () => syn.$w.transactionAction('DD01'));
        },

        btnRequest_click() {
            $this.method.process('UW01', '승인을 요청했습니다');
        },

        btnApprove_click() {
            $acc.confirm(`${$this.prop.journal.JournalNo} 전표를 승인할까요? 승인한 전표는 수정하거나 삭제할 수 없습니다.`, '전표 승인', () => $this.method.process('UW02', '전표를 승인했습니다'));
        },

        btnReject_click() {
            const reason = syn.$l.get('txtRejectReason').value.trim();
            if (reason == '') {
                syn.$w.alert('반려 사유를 입력하세요');
                return;
            }

            $this.method.process('UW03', '전표를 반려했습니다', { RejectReason: reason });
        },

        btnReverse_click() {
            $acc.confirm(`${$this.prop.journal.JournalNo} 전표의 차변과 대변을 바꾼 역분개 전표를 오늘 날짜로 만들까요?`, '역분개', async () => {
                const [reversal] = await $acc.call({ functionID: 'MD01', values: { JournalNo: $this.prop.journal.JournalNo }, outputs: ['Form'] }) || [];
                if (reversal) {
                    syn.$w.notify('success', `역분개 전표 ${reversal.ReversalNo}을(를) 준비했습니다`);
                    $this.prop.openNo = reversal.ReversalNo;
                    syn.$w.transactionAction('LD01');
                }
            });
        }
    },

    method: {
        async process(functionID, message, values) {
            const journalNo = $this.prop.journal.JournalNo;
            const result = await $acc.run({ functionID: functionID, commandType: 'W', values: { JournalNo: journalNo, ...values } });
            if (result) {
                syn.$w.notify('success', message);
                syn.$l.get('txtRejectReason').value = '';
                $this.prop.openNo = journalNo;
                syn.$w.transactionAction('LD01');
            }
        },

        openJournal(journal) {
            location.href = `/view/ACC/ACC021.html?journalNo=${encodeURIComponent(journal.JournalNo)}`;
        },

        selectJournal(journal) {
            $this.prop.journal = journal;
            const status = journal ? journal.Status : '';
            const isEditable = ['DRAFT', 'REJECTED'].includes(status);
            $this.prop.openNo = journal ? journal.JournalNo : '';
            syn.$l.get('txtJournalNo').value = journal ? journal.JournalNo : '';
            syn.$l.get('lblJournalNo').textContent = journal ? `${journal.JournalNo} ${journal.Description}` : '전표를 선택하세요';
            syn.$l.get('btnEdit').disabled = isEditable == false;
            syn.$l.get('btnDelete').disabled = isEditable == false;
            syn.$l.get('btnRequest').disabled = isEditable == false;
            syn.$l.get('btnApprove').disabled = status != 'REQUESTED';
            syn.$l.get('btnReject').disabled = status != 'REQUESTED';
            syn.$l.get('txtRejectReason').disabled = status != 'REQUESTED';
            syn.$l.get('btnReverse').disabled = status != 'POSTED';
            if (journal) {
                syn.$w.transactionAction('LD02');
            }
            else {
                syn.uicontrols.$auigrid.clear('grdJournalLine');
                syn.uicontrols.$auigrid.clear('grdHistory');
            }
        }
    }
};
