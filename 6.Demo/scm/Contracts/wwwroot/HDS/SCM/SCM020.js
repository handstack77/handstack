'use strict';
let $SCM020 = {
    transaction: {
        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Stock' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '계획 기준 재고를 저장했습니다');
                $this.method.loadStock();
            }
        },

        MD03: {
            inputs: [{ type: 'List', dataFieldID: 'PlanLine' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '발주 수량을 저장했습니다');
                $this.method.load(syn.$l.get('txtPlanNo').value);
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('scm', () => {
                $this.method.load();
                $this.method.loadStock();
            });
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load(syn.$l.get('txtPlanNo').value);
            $this.method.loadStock();
        },

        async btnCalculate_click() {
            const result = await $demo.call({
                functionID: 'UW01',
                commandType: 'W',
                values: { RequiredDate: syn.uicontrols.$datepicker.getValue('dtpRequiredDate') },
                outputs: ['Form']
            });
            if (result) {
                syn.$w.notify('success', `${result[0].PlanNo} 계획을 만들었습니다`);
                $this.method.load(result[0].PlanNo);
            }
        },

        grdPlan_rowClick(elID, rowIndex, row) {
            $this.method.selectPlan(row);
        },

        btnSaveLine_click() {
            if ($this.method.validate('grdPlanLine', 'OrderQty', '발주 수량', 1)) {
                syn.$w.transactionAction('MD03');
            }
        },

        btnSaveStock_click() {
            if ($this.method.validate('grdStock', 'OnHand', '현재고', 0)) {
                syn.$w.transactionAction('MD01');
            }
        },

        btnCancel_click() {
            const planNo = syn.$l.get('txtPlanNo').value;
            $demo.confirm(`${planNo} 계획을 취소할까요?`, '계획 취소', async () => {
                if (await $demo.call({ functionID: 'UD02', values: { PlanNo: planNo } })) {
                    $this.method.load(planNo);
                }
            });
        },

        btnConfirm_click() {
            const planNo = syn.$l.get('txtPlanNo').value;
            $demo.confirm(`${planNo} 계획을 확정할까요? 확정하면 수량을 바꾸거나 취소할 수 없습니다.`, '계획 확정', async () => {
                if (await $demo.call({ functionID: 'UW02', commandType: 'W', values: { PlanNo: planNo }, outputs: ['Form'] })) {
                    syn.$w.notify('success', `${planNo} 계획을 확정했습니다`);
                    $this.method.load(planNo);
                    $this.method.loadStock();
                }
            });
        }
    },

    method: {
        async load(planNo) {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Grid'] });
            if (result == null) {
                return;
            }

            const [plans] = result;
            syn.uicontrols.$opengrid.setValue('grdPlan', plans);
            $demo.updateGridState('grdPlan', 'lblPlanCount', 'divPlanEmpty');
            $this.method.selectPlan(plans.find((plan) => plan.PlanNo == planNo) || plans[0]);
        },

        async loadStock() {
            const result = await $demo.call({ functionID: 'LD03', outputs: ['Grid'], noProgress: true });
            if (result) {
                syn.uicontrols.$opengrid.setValue('grdStock', result[0]);
            }
        },

        async selectPlan(plan) {
            const isDraft = plan != null && plan.Status == 'DRAFT';
            syn.$l.get('txtPlanNo').value = plan ? plan.PlanNo : '';
            syn.$l.get('lblPlanNo').textContent = plan ? `${plan.PlanNo} · ${plan.StatusName}` : '계획을 선택하세요';
            ['btnSaveLine', 'btnCancel', 'btnConfirm'].forEach((id) => {
                syn.$l.get(id).disabled = isDraft == false;
            });
            if (plan == null) {
                syn.uicontrols.$opengrid.clear('grdPlanLine');
                return;
            }

            const result = await $demo.call({ functionID: 'LD02', values: { PlanNo: plan.PlanNo }, outputs: ['Grid'], noProgress: true });
            if (result && syn.$l.get('txtPlanNo').value == plan.PlanNo) {
                syn.uicontrols.$opengrid.setValue('grdPlanLine', result[0]);
            }
        },

        validate(gridID, field, fieldName, min) {
            const invalid = syn.uicontrols.$opengrid.getGridData(gridID).find((item) => Number.isInteger(Number(item[field])) == false || Number(item[field]) < min);
            if (invalid) {
                syn.$w.alert(`${invalid.ItemName}의 ${fieldName}은 ${min} 이상의 정수로 입력하세요`);
                return false;
            }

            return true;
        }
    }
};
