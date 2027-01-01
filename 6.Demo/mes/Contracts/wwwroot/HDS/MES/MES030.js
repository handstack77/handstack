'use strict';
let $MES030 = {
    prop: {
        orders: [],
        order: null,
        operation: null
    },

    transaction: {
        UD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '공정을 시작했습니다');
                $this.method.reload();
            }
        },

        UW01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Form', dataFieldID: 'MainForm' }],
            callback() {
                syn.$w.notify('success', '작업지시를 완료하고 생산 완료 이벤트를 남겼습니다');
                $this.method.reload();
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('mes', () => {
                syn.uicontrols.$barcalender.setValue('calWorkDate', $date.toString(new Date(), 'd'));
                $this.method.reload();
            });
        }
    },

    event: {
        calWorkDate_change() {
            $this.method.loadOrders(null);
        },

        calWorkDate_viewChange(evt) {
            $this.method.loadCalendar(evt.detail.year, evt.detail.month);
        },

        grdOrder_rowClick(elID, rowIndex, row) {
            $this.method.selectOrder(row.WorkOrderNo);
        },

        grdOperation_rowClick(elID, rowIndex, row) {
            $this.method.selectOperation(row.OpSeq);
        },

        btnStart_click() {
            syn.$w.transactionAction('UD01');
        },

        async btnResult_click() {
            const values = {
                WorkOrderNo: $this.prop.order.WorkOrderNo,
                OpSeq: $this.prop.operation.OpSeq,
                GoodQty: Number(syn.$l.get('txtGoodQty').value),
                DefectQty: Number(syn.$l.get('txtDefectQty').value),
                DefectCode: syn.$l.get('ddlDefectCode').value,
                WorkerName: syn.$l.get('txtWorkerName').value.trim()
            };
            const message = $this.method.checkResult(values);
            if (message != '') {
                syn.$w.alert(message);
                return;
            }

            const result = await $demo.call({ functionID: 'MD01', values, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', result[0].OperationStatus == 'DONE' ? '공정을 끝냈습니다' : `실적을 등록했습니다. ${$demo.number(result[0].RemainQty)}개 남았습니다`);
                $this.method.reload();
            }
        },

        btnComplete_click() {
            $demo.confirm(`${$this.prop.order.WorkOrderNo} 작업지시를 완료할까요? 완료하면 되돌릴 수 없습니다.`, '작업지시 완료', () => syn.$w.transactionAction('UW01', { commandType: 'W', endpoint: 'workflow' }));
        }
    },

    method: {
        reload() {
            const control = syn.uicontrols.$barcalender.getControl('calWorkDate');
            $this.method.loadCalendar(control.year, control.month);
            $this.method.loadOrders($this.prop.order ? $this.prop.order.WorkOrderNo : null);
        },

        async loadCalendar(year, month) {
            const [days] = await $demo.call({ functionID: 'LD02', values: { WorkMonth: `${year}-${String(month).padStart(2, '0')}` }, outputs: ['Grid'], noProgress: true }) || [[]];
            const control = syn.uicontrols.$barcalender.getControl('calWorkDate');
            control.setting.highlights = Object.fromEntries(days.map((day) => [day.WorkDate, day.OpenCount > 0 ? 'bg-blue-lt' : 'bg-green-lt']));
            syn.uicontrols.$barcalender.render(control);
        },

        async loadOrders(workOrderNo) {
            const [orders] = await $demo.call({ functionID: 'LD01', values: { WorkDate: syn.uicontrols.$barcalender.getValue('calWorkDate') }, outputs: ['Grid'] }) || [[]];
            $this.prop.orders = orders;
            syn.uicontrols.$opengrid.setValue('grdOrder', orders.map(({ Operations, ...order }) => ({
                ...order, Progress: `${Operations.filter((item) => item.Status == 'DONE').length} / ${Operations.length}`
            })));
            $demo.updateGridState('grdOrder', 'lblOrderCount', 'divOrderEmpty');
            const selected = orders.find((item) => item.WorkOrderNo == workOrderNo) || orders.find((item) => item.Status == 'RUNNING') || orders[0];
            $this.method.selectOrder(selected ? selected.WorkOrderNo : null);
        },

        selectOrder(workOrderNo) {
            const order = $this.prop.orders.find((item) => item.WorkOrderNo == workOrderNo) || null;
            const operations = order ? order.Operations : [];
            $this.prop.order = order;
            syn.$l.get('txtWorkOrderNo').value = order ? order.WorkOrderNo : '';
            syn.$l.get('lblWorkOrderNo').textContent = order ? `${order.WorkOrderNo} ${order.ItemName}` : '작업지시를 선택하세요';
            syn.$l.get('btnComplete').disabled = order == null || order.Status != 'RUNNING' || operations.some((item) => item.Status != 'DONE');
            syn.uicontrols.$opengrid.setValue('grdOperation', operations);
            const current = operations.find((item) => item.Status == 'RUN') || operations.find((item) => item.StartableYN == 'Y');
            $this.method.selectOperation(current ? current.OpSeq : null);
        },

        selectOperation(opSeq) {
            const operation = $this.prop.order ? $this.prop.order.Operations.find((item) => item.OpSeq == opSeq) || null : null;
            const isRunning = operation != null && operation.Status == 'RUN';
            $this.prop.operation = operation;
            syn.$l.get('txtOpSeq').value = operation ? operation.OpSeq : '';
            syn.$l.get('lblOperation').textContent = operation ? `${operation.ProcessName} (${operation.StatusName})` : '진행 중인 공정을 선택하세요';
            syn.$l.get('btnStart').disabled = operation == null || operation.StartableYN != 'Y';
            syn.$l.get('btnResult').disabled = isRunning == false;
            syn.$l.get('txtGoodQty').value = isRunning ? operation.RemainQty : 0;
            syn.$l.get('txtDefectQty').value = 0;
            syn.$l.get('ddlDefectCode').value = '';
        },

        checkResult({ GoodQty, DefectQty, DefectCode, WorkerName }) {
            if ([GoodQty, DefectQty].some((qty) => Number.isInteger(qty) == false || qty < 0) || GoodQty + DefectQty == 0) {
                return '양품과 불량은 0 이상의 정수로 입력하고, 합계는 1 이상이어야 합니다';
            }

            if (GoodQty + DefectQty > $this.prop.operation.RemainQty) {
                return `남은 수량 ${$demo.number($this.prop.operation.RemainQty)}개보다 많이 등록할 수 없습니다`;
            }

            if ((DefectQty > 0) != (DefectCode != '')) {
                return '불량이 있을 때만 불량 원인을 선택하세요';
            }

            return WorkerName == '' ? '작업자를 입력하세요' : '';
        }
    }
};
