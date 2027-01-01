'use strict';
let $SCM040 = {
    prop: {
        line: null
    },

    hook: {
        pageLoad() {
            $demo.start('scm', () => {
                $this.method.load();
                $this.method.loadServer();
            });
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
            $this.method.loadServer();
        },

        async btnStart_click() {
            if (await $demo.call({ functionID: 'UA01', commandType: 'A', outputs: ['Form'] })) {
                $this.method.loadServer();
            }
        },

        async btnStop_click() {
            if (await $demo.call({ functionID: 'UA02', commandType: 'A', outputs: ['Form'] })) {
                $this.method.loadServer();
            }
        },

        chkDelay_change() {
            $this.method.load();
        },

        grdOpenLine_rowClick(elID, rowIndex, row) {
            $this.method.selectLine(row);
        },

        async btnRequest_click() {
            const line = $this.prop.line;
            const result = await $demo.call({ functionID: 'UW01', commandType: 'W', values: { PlanNo: line.PlanNo, LineNo: line.LineNo }, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `${line.SiteName}에서 ${result[0].PromisedDate} 납품을 약속했습니다`);
                $this.method.load();
            }
        },

        btnReceive_click() {
            const line = $this.prop.line;
            const action = line.SupplyType == 'MAKE' ? '생산 완료' : '입고';
            $demo.confirm(`${line.ItemName} ${$demo.number(line.OrderQty)}개를 ${action} 처리할까요? 처리하면 되돌릴 수 없습니다.`, action, async () => {
                if (await $demo.call({ functionID: 'UD02', values: { PlanNo: line.PlanNo, LineNo: line.LineNo } })) {
                    syn.$w.notify('success', `${action} 처리하고 재고를 바꿨습니다`);
                    $this.method.load();
                }
            });
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', values: { DelayYN: syn.$l.get('chkDelay').checked ? 'Y' : '' }, outputs: ['Grid'] });
            if (result) {
                syn.uicontrols.$opengrid.setValue('grdOpenLine', result[0]);
                $demo.updateGridState('grdOpenLine', 'lblOpenLineCount', 'divOpenLineEmpty');
                $this.method.selectLine(null);
            }
        },

        selectLine(line) {
            $this.prop.line = line;
            syn.$l.get('btnReceive').disabled = line == null;
            syn.$l.get('btnRequest').disabled = line == null || line.SupplyType != 'BUY';
        },

        async loadServer() {
            const result = await $demo.call({ functionID: 'GA01', commandType: 'A', outputs: ['Form'], noProgress: true });
            const isRunning = result != null && result[0].Status == 'Running';
            const badge = syn.$l.get('lblServerStatus');
            badge.textContent = isRunning ? '실행 중' : '중지됨';
            badge.className = `badge ms-2 ${isRunning ? 'bg-green-lt' : 'bg-secondary-lt'}`;
            syn.$l.get('btnStart').disabled = isRunning;
            syn.$l.get('btnStop').disabled = isRunning == false;
            $this.method.loadExternal(isRunning);
        },

        async loadExternal(isRunning) {
            const proxyUrl = '/forwarder/api/proxy/pipe?requestKey=';
            let capacities = [];
            if (isRunning) {
                const response = await fetch(`${proxyUrl}scm-capacity`).catch(() => null);
                capacities = response && response.ok ? await response.json() : [];
            }

            syn.uicontrols.$opengrid.setValue('grdCapacity', capacities);
            $demo.toggleEmpty('grdCapacity', 'divCapacityEmpty', capacities.length == 0);
            syn.$l.get('ifrNotice').src = capacities.length > 0 ? `${proxyUrl}scm-notice` : 'about:blank';
        }
    }
};
