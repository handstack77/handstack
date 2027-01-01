'use strict';
let $BIA030 = {
    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Target' }],
            callback() {
                $this.method.renderChart();
            }
        },

        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Target' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '목표를 저장했습니다');
                syn.$w.transactionAction('LD01');
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('bia', () => {
                const year = new Date().getFullYear();
                syn.$l.get('ddlTargetYear').innerHTML = [year + 1, year, year - 1].map((item) => `<option value="${item}"${item == year ? ' selected' : ''}>${item}</option>`).join('');
                syn.$w.transactionAction('LD01');
            });
        }
    },

    event: {
        ddlTargetYear_change() {
            syn.$w.transactionAction('LD01');
        },

        ddlKpi_change() {
            $this.method.renderChart();
        },

        grdTarget_cellEditEnd(elID, rowIndex, field, oldValue, newValue, row) {
            const value = Number(newValue);
            const message = row.LockName != '' ? '보고서를 발행한 달의 목표는 바꿀 수 없습니다'
                : newValue === '' || Number.isFinite(value) == false || value < 0 ? '목표는 0 이상의 숫자로 입력하세요'
                    : field == 'MarginTarget' && value > 100 ? '이익률 목표는 100% 이하로 입력하세요' : '';
            if (message != '') {
                syn.$w.alert(message);
                syn.uicontrols.$opengrid.setCellValue(elID, rowIndex, field, oldValue);
                syn.uicontrols.$opengrid.setFlag(elID, rowIndex, 'R');
            }
        },

        btnSave_click() {
            const changes = syn.uicontrols.$opengrid.getUpdateItems('grdTarget');
            if (changes.length == 0) {
                syn.$w.alert('바꾼 목표가 없습니다');
                return;
            }

            $demo.confirm(`${changes.length}개 달의 목표를 저장할까요?`, '목표 저장', () => syn.$w.transactionAction('MD01'));
        },

        btnApply_click() {
            const text = syn.$l.get('txtGrowthRate').value;
            const growthRate = Number(text);
            if (text == '' || Number.isInteger(growthRate) == false || growthRate < -50 || growthRate > 100) {
                syn.$w.alert('증감률은 -50에서 100 사이의 정수로 입력하세요');
                return;
            }

            const year = syn.$l.get('ddlTargetYear').value;
            $demo.confirm(`${year - 1}년 실적에 ${growthRate}%를 적용해 ${year}년 목표를 만들까요? 이미 입력한 목표도 바뀝니다. 이익률은 전년 값을 그대로 씁니다.`, '목표 만들기', async () => {
                const [result] = await $demo.call({ functionID: 'UD01', values: { TargetYear: year, GrowthRate: growthRate }, outputs: ['Form'] }) || [];
                if (result == null) {
                    return;
                }

                if (result.AppliedCount == 0) {
                    syn.$w.alert(`목표를 만들 달이 없습니다. ${result.BaseYear}년 실적이 있는지 확인하세요`);
                    return;
                }

                syn.$w.notify('success', `${result.AppliedCount}개 달의 목표를 만들었습니다${result.LockedCount > 0 ? `. 발행한 ${result.LockedCount}개 달은 제외했습니다` : ''}`);
                syn.$w.transactionAction('LD01');
            });
        }
    },

    method: {
        renderChart() {
            const control = syn.$l.get('ddlKpi');
            const rows = syn.uicontrols.$opengrid.getGridData('grdTarget');
            syn.uicontrols.$chartjs.setConfig('chtTarget', {
                type: 'bar',
                data: {
                    labels: rows.map((item) => item.TargetMonth),
                    datasets: [
                        { type: 'line', label: '목표', data: rows.map((item) => item[`${control.value}Target`] || null), borderColor: $bia.color.target, backgroundColor: $bia.color.target, borderWidth: 2, pointRadius: 3 },
                        { type: 'bar', label: '실적', data: rows.map((item) => item[`${control.value}Actual`]), backgroundColor: $bia.color.actual, maxBarThickness: 24, borderRadius: 4 }
                    ]
                },
                options: { interaction: { mode: 'index', intersect: false }, scales: { x: { grid: { display: false } }, y: { beginAtZero: true } } }
            });
        }
    }
};
