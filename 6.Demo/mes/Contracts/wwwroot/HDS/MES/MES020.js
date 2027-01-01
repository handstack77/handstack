'use strict';
let $MES020 = {
    prop: {
        schedule: []
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Demand' }],
            callback() {
                $demo.updateGridState('grdDemand', 'lblDemandCount', 'divDemandEmpty');
                syn.$l.get('btnCreate').disabled = syn.uicontrols.$opengrid.countRows('grdDemand') == 0;
            }
        },

        LD02: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Order' }],
            callback() {
                $demo.updateGridState('grdOrder', 'lblOrderCount', 'divOrderEmpty');
                $this.method.selectOrder(null);
            }
        },

        MD02: {
            inputs: [{ type: 'List', dataFieldID: 'Demand' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '선택한 요청으로 작업지시를 만들었습니다');
                $this.method.load();
            }
        },

        UD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '작업지시를 취소했습니다');
                $this.method.load();
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('mes', async () => {
                const [items] = await $demo.call({ transactionID: 'MES010', functionID: 'LD01', outputs: ['Grid'] }) || [[]];
                syn.$l.get('ddlItemCode').replaceChildren(...items.map((item) => new Option(`${item.ItemCode} ${item.ItemName}`, item.ItemCode)));
                $this.method.load();
            });
        }
    },

    event: {
        async btnImport_click() {
            const before = syn.uicontrols.$opengrid.countRows('grdDemand');
            const result = await $demo.call({ functionID: 'MD01', outputs: ['Form'] });
            if (result) {
                const added = result[0].OpenCount - before;
                syn.$w.notify('success', added > 0 ? `생산 요청 ${added}건을 가져왔습니다` : '새로 가져올 ERP 수주가 없습니다');
                syn.$w.transactionAction('LD01');
            }
        },

        btnCreate_click() {
            const count = syn.uicontrols.$opengrid.getGridData('grdDemand').filter((item) => $string.toBoolean(item.SelectYN) == true).length;
            if (count == 0) {
                syn.$w.alert('작업지시를 만들 요청을 선택하세요');
                return;
            }

            syn.$w.transactionAction('MD02');
        },

        async btnSave_click() {
            const values = {
                ItemCode: syn.$l.get('ddlItemCode').value,
                PlanQty: Number(syn.$l.get('txtPlanQty').value),
                DueDate: syn.uicontrols.$datepicker.getValue('dtpDueDate'),
                Priority: syn.$l.get('ddlPriority').value,
                Remark: syn.$l.get('txtRemark').value
            };
            if (Number.isInteger(values.PlanQty) == false || values.PlanQty <= 0 || values.DueDate == '') {
                syn.$w.alert('수량은 1 이상의 정수로, 납기는 날짜로 입력하세요');
                return;
            }

            const result = await $demo.call({ functionID: 'MD03', values, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `작업지시 ${result[0].WorkOrderNo}을(를) 등록했습니다`);
                $this.method.load();
            }
        },

        btnSearch_click() {
            syn.$w.transactionAction('LD02');
        },

        grdOrder_rowClick(elID, rowIndex, row) {
            $this.method.selectOrder(row);
        },

        btnCancel_click() {
            $demo.confirm(`${syn.$l.get('txtWorkOrderNo').value} 작업지시를 취소할까요?`, '작업지시 취소', () => syn.$w.transactionAction('UD01'));
        },

        async btnSuggest_click() {
            const result = await $demo.call({ functionID: 'GF01', commandType: 'F', values: { Rule: syn.$l.get('ddlRule').value }, outputs: ['Grid', 'Grid', 'Form'] });
            if (result == null) {
                return;
            }

            const [schedule, orders, summary] = result;
            syn.uicontrols.$opengrid.setValue('grdSchedule', schedule);
            syn.uicontrols.$opengrid.setValue('grdOrderPlan', orders);
            $this.prop.schedule = schedule;
            syn.$l.get('btnConfirm').disabled = summary.ScheduleCount == 0;
            syn.$l.get('lblScheduleSummary').textContent = summary.ScheduleCount == 0
                ? '배정할 대기 공정이 없습니다'
                : `${summary.RuleName}: 작업지시 ${summary.OrderCount}건, 공정 ${summary.ScheduleCount}개, 마지막 종료 ${summary.LastEnd}, 납기 지연 ${summary.LateCount}건`;
        },

        btnConfirm_click() {
            $demo.confirm('계산한 일정을 저장하고 작업지시를 확정할까요? 대기 공정의 기존 일정은 새 일정으로 바뀝니다.', '일정 확정', () => $this.method.confirmSchedule());
        }
    },

    method: {
        load() {
            syn.uicontrols.$opengrid.clear('grdSchedule');
            syn.uicontrols.$opengrid.clear('grdOrderPlan');
            $this.prop.schedule = [];
            syn.$l.get('btnConfirm').disabled = true;
            syn.$w.transactionAction('LD01');
            syn.$w.transactionAction('LD02');
        },

        async confirmSchedule() {
            const schedule = $this.prop.schedule.map(({ WorkOrderNo, OpSeq, EquipmentCode, PlanStart, PlanEnd }) => ({ WorkOrderNo, OpSeq, EquipmentCode, PlanStart, PlanEnd }));
            const result = await $demo.call({ functionID: 'MD04', values: { ScheduleJson: JSON.stringify(schedule) }, outputs: ['Form'] });
            if (result) {
                syn.$w.notify('success', `일정을 저장했습니다. 시작할 수 있는 작업지시는 ${result[0].ReleasedCount}건입니다`);
                $this.method.load();
            }
        },

        selectOrder(order) {
            syn.$l.get('txtWorkOrderNo').value = order ? order.WorkOrderNo : '';
            syn.$l.get('btnCancel').disabled = order == null || ['PLANNED', 'RELEASED'].includes(order.Status) == false;
        }
    }
};
