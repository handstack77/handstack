'use strict';
let $SCM000 = {
    hook: {
        pageLoad() {
            $demo.start('scm', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, demands, openLines, risks] = result;
            ['DemandQty', 'OpenLines', 'DelayedLines', 'RiskItems'].forEach((field) => {
                syn.$l.get(`lbl${field}`).textContent = $demo.number(summary[field]);
            });
            syn.uicontrols.$echarts.setValue('chtDemand', demands);
            syn.uicontrols.$opengrid.setValue('grdOpenLine', openLines);
            syn.uicontrols.$opengrid.setValue('grdRisk', risks);
            $demo.updateGridState('grdOpenLine', 'lblOpenLineCount', 'divOpenLineEmpty');
            $demo.updateGridState('grdRisk', 'lblRiskCount', 'divRiskEmpty');
        }
    }
};
