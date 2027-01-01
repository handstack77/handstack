'use strict';
let $SCM000 = {
    hook: {
        pageLoad() {
            $scm.start('scm', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        }
    },

    method: {
        async load() {
            const result = await $scm.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, demands, openLines, risks] = result;
            ['DemandQty', 'OpenLines', 'DelayedLines', 'RiskItems'].forEach((field) => {
                syn.$l.get(`lbl${field}`).textContent = $scm.number(summary[field]);
            });
            syn.uicontrols.$echarts.setValue('chtDemand', demands);
            syn.uicontrols.$auigrid.setValue('grdOpenLine', openLines);
            syn.uicontrols.$auigrid.setValue('grdRisk', risks);
            $scm.updateGridState('grdOpenLine', 'lblOpenLineCount', 'divOpenLineEmpty');
            $scm.updateGridState('grdRisk', 'lblRiskCount', 'divRiskEmpty');
        }
    }
};
