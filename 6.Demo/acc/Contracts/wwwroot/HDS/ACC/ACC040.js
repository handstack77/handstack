'use strict';
let $ACC040 = {
    prop: {
        period: null,
        openPeriod: ''
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'PeriodList' }],
            callback() {
                const periods = syn.uicontrols.$opengrid.getGridData('grdPeriod');
                $this.method.selectPeriod(periods.find((item) => item.Period == $this.prop.openPeriod) || null);
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'History' }]
        }
    },

    hook: {
        pageLoad() {
            $acc.start(() => syn.$w.transactionAction('LD01'));
        },

        frameEvent(eventName, detail) {
            if (eventName == 'transactionException' && detail.functionID == 'US01') {
                syn.$w.transactionAction('LD01');
            }
        }
    },

    event: {
        btnRefresh_click() {
            syn.$w.transactionAction('LD01');
        },

        grdPeriod_rowClick(elID, rowIndex, row) {
            $this.method.selectPeriod(row);
        },

        btnClose_click() {
            const period = $this.prop.period.Period;
            $demo.confirm(`${period} 기간을 마감할까요? 마감하면 이 달의 전표를 등록하거나 승인할 수 없습니다.`, '월 마감', async () => {
                const result = await $acc.run({ functionID: 'US01', commandType: 'S', values: { Period: period, CloseKey: $acc.newKey() } });
                if (result) {
                    syn.$w.notify('success', `${period} 기간을 마감했습니다`);
                    syn.$w.transactionAction('LD01');
                }
            });
        },

        async btnReopen_click() {
            const period = $this.prop.period.Period;
            const reason = syn.$l.get('txtReason').value.trim();
            if (reason == '') {
                syn.$w.alert('마감 취소 사유를 입력하세요');
                return;
            }

            const result = await $acc.run({ functionID: 'UW01', commandType: 'W', values: { Period: period, Reason: reason } });
            if (result) {
                syn.$w.notify('success', `${period} 마감을 취소했습니다`);
                syn.$l.get('txtReason').value = '';
                syn.$w.transactionAction('LD01');
            }
        }
    },

    method: {
        selectPeriod(period) {
            $this.prop.period = period;
            $this.prop.openPeriod = period ? period.Period : '';
            const status = period ? period.Status : '';
            const canReopen = ['CLOSED', 'CLOSING'].includes(status) && period.OpeningYN == 'N';
            syn.$l.get('txtPeriod').value = period ? period.Period : '';
            syn.$l.get('lblPeriod').textContent = period ? period.Period : '기간을 선택하세요';
            syn.$l.get('btnClose').disabled = status != 'OPEN';
            syn.$l.get('btnReopen').disabled = canReopen == false;
            syn.$l.get('txtReason').disabled = canReopen == false;
            if (period) {
                syn.$w.transactionAction('LD02');
            }
            else {
                syn.uicontrols.$opengrid.clear('grdHistory');
            }
        }
    }
};
