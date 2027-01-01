'use strict';
let $MES040 = {
    prop: {
        equipment: null,
        isRunning: false,
        isChecking: false
    },

    hook: {
        pageLoad() {
            $demo.start('mes', () => {
                const showError = syn.$w.serviceClientException;
                syn.$w.serviceClientException = (title, message, stack) => {
                    if ($this.prop.isChecking) {
                        $this.method.showServer(null);
                        return;
                    }

                    showError(title, message, stack);
                    $this.method.loadServer();
                };
                $this.method.load();
                $this.method.loadOee();
                $this.method.loadServer();
            });
        }
    },

    event: {
        btnServerStart_click() {
            $this.method.manageServer('UA02');
        },

        btnServerStop_click() {
            $this.method.manageServer('UA03');
        },

        btnCollect_click() {
            $this.method.collect();
        },

        grdEquipment_rowClick(elID, rowIndex, row) {
            $this.method.selectEquipment(row);
        },

        btnRun_click() {
            $this.method.sendCommand('start');
        },

        btnIdle_click() {
            $this.method.sendCommand('stop');
        },

        btnAlarm_click() {
            $this.method.sendCommand('alarm');
        },

        btnReset_click() {
            $this.method.sendCommand('reset');
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [equipments, downtimes] = result;
            syn.uicontrols.$opengrid.setValue('grdEquipment', equipments);
            syn.uicontrols.$opengrid.setValue('grdDowntime', downtimes);
            $demo.updateGridState('grdDowntime', 'lblDowntimeCount', 'divDowntimeEmpty');
            const selected = $this.prop.equipment;
            $this.method.selectEquipment(selected ? equipments.find((item) => item.EquipmentCode == selected.EquipmentCode) : null);
        },

        async loadOee() {
            const [oee] = await $demo.call({ functionID: 'LD02', outputs: ['Grid'] }) || [[]];
            syn.uicontrols.$echarts.setValue('chtOee', oee);
            syn.uicontrols.$opengrid.setValue('grdOee', oee);
        },

        async loadServer() {
            $this.prop.isChecking = true;
            const result = await $demo.call({ functionID: 'GA01', commandType: 'A', outputs: ['Form'], noProgress: true });
            if (result) {
                $this.method.showServer(result[0]);
            }
        },

        showServer(server) {
            const isRunning = server != null && server.Status == 'Running';
            $this.prop.isChecking = false;
            $this.prop.isRunning = isRunning;
            const stoppedText = server == null ? '상태를 확인할 수 없음. apibridge 모듈을 --modules에 넣었는지 확인하세요' : '중지됨';
            syn.$l.get('lblServerStatus').textContent = isRunning ? `실행 중 (${server.BaseUrl})` : stoppedText;
            syn.$l.get('btnServerStart').disabled = server == null || isRunning;
            syn.$l.get('btnServerStop').disabled = isRunning == false;
            syn.$l.get('btnCollect').disabled = isRunning == false;
            $this.method.selectEquipment($this.prop.equipment);
        },

        async manageServer(functionID) {
            const isStart = functionID == 'UA02';
            if (isStart) {
                syn.$w.notify('information', '서버를 시작합니다. 처음에는 빌드하느라 1분쯤 걸릴 수 있습니다');
            }

            const result = await $demo.call({ functionID, commandType: 'A', outputs: ['Form'] });
            if (result && result[0].Success == false) {
                syn.$w.alert(result[0].Message);
            }

            await $this.method.loadServer();
            if (isStart && $this.prop.isRunning) {
                await $this.method.collect();
            }
        },

        async collect() {
            const result = await $demo.call({ functionID: 'MW01', commandType: 'W', outputs: ['Form'] });
            if (result == null) {
                return;
            }

            syn.$w.notify('success', `${result[0].CollectedAt} 기준 설비 ${result[0].SavedCount}대의 상태를 저장했습니다`);
            await $this.method.load();
        },

        async sendCommand(command) {
            const result = await $demo.call({ functionID: 'UA01', commandType: 'A', values: { EquipmentCode: $this.prop.equipment.EquipmentCode, Command: command }, outputs: ['Form'] });
            if (result) {
                await $this.method.collect();
            }
        },

        selectEquipment(equipment) {
            $this.prop.equipment = equipment || null;
            const status = equipment && $this.prop.isRunning ? equipment.Status : '';
            syn.$l.get('lblEquipment').textContent = equipment ? `${equipment.EquipmentCode} ${equipment.EquipmentName}` : '명령을 보낼 설비를 선택하세요';
            syn.$l.get('btnRun').disabled = status != 'IDLE';
            syn.$l.get('btnIdle').disabled = status != 'RUN';
            syn.$l.get('btnAlarm').disabled = ['IDLE', 'RUN'].includes(status) == false;
            syn.$l.get('btnReset').disabled = status != 'ALARM';
        }
    }
};
