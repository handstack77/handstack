'use strict';
let $SCM010 = {
    prop: {
        itemCode: ''
    },

    transaction: {
        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Forecast' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '조정한 예측을 저장했습니다');
                $this.method.load();
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('scm', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        async btnImport_click() {
            const result = await $demo.call({ functionID: 'UD01', outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `수주 이벤트 ${$demo.number(result[0].ImportCount)}건을 가져왔습니다`);
                $this.method.load();
            }
        },

        btnForecast_click() {
            $demo.confirm('예측을 다시 계산하면 조정한 수량이 계산 값으로 바뀝니다. 계속할까요?', '예측 계산', async () => {
                const result = await $demo.call({ functionID: 'UW01', commandType: 'W', outputs: ['Form'] });
                if (result) {
                    syn.$w.notify('success', `${result[0].ForecastCount}개 제품의 수요를 예측했습니다`);
                    $this.method.load();
                }
            });
        },

        btnSave_click() {
            const invalid = syn.uicontrols.$opengrid.getGridData('grdForecast').find((item) => Number.isInteger(Number(item.AdjustQty)) == false || Number(item.AdjustQty) < 0);
            if (invalid) {
                syn.$w.alert(`${invalid.ItemName}의 조정 예측은 0 이상의 정수로 입력하세요`);
                return;
            }

            syn.$w.transactionAction('MD01');
        },

        grdForecast_rowClick(elID, rowIndex, row) {
            $this.method.loadHistory(row);
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [forecasts, orders] = result;
            syn.uicontrols.$opengrid.setValue('grdForecast', forecasts);
            syn.uicontrols.$opengrid.setValue('grdOrder', orders);
            $demo.updateGridState('grdForecast', 'lblForecastCount');
            $demo.updateGridState('grdOrder', 'lblOrderCount', 'divOrderEmpty');
            $this.method.loadHistory(forecasts.find((item) => item.ItemCode == $this.prop.itemCode) || forecasts[0]);
        },

        async loadHistory(item) {
            $this.prop.itemCode = item.ItemCode;
            const result = await $demo.call({ functionID: 'LD02', values: { ItemCode: item.ItemCode }, outputs: ['Grid'], noProgress: true });
            if (result) {
                syn.$l.get('lblChartTitle').textContent = `${item.ItemName} 월별 추이`;
                syn.uicontrols.$echarts.setValue('chtHistory', result[0]);
            }
        }
    }
};
