'use strict';
let $MES060 = {
    hook: {
        pageLoad() {
            $mes.start('mes', async () => {
                const [options] = await $mes.call({ functionID: 'LD01', outputs: ['Grid'] }) || [[]];
                syn.uicontrols.$filtertagtextlist.setValue('ftlFilter', options);
                $this.method.search();
            });
        }
    },

    event: {
        btnSearch_click() {
            $this.method.search();
        },

        async grdResult_cellClick({ item: row }) {
            const result = await $mes.call({ functionID: 'GD01', values: { WorkOrderNo: row.WorkOrderNo }, outputs: ['Form', 'Grid'] });
            if (result == null) {
                return;
            }

            const [order, history] = result;
            syn.$l.get('lblWorkOrderNo').textContent = order.WorkOrderNo;
            syn.$l.get('lblOrderSummary').textContent = `${order.ItemName}, 계획 ${$mes.number(order.PlanQty)}개, 양품 ${$mes.number(order.GoodQty)}개, 불량 ${$mes.number(order.DefectQty)}개, 납기 ${order.DueDate}, ${order.StatusName}${order.SourceDocNo ? `, 근거 ${order.SourceDocNo}` : ''}`;
            syn.uicontrols.$auigrid.setValue('grdHistory', history);
        }
    },

    method: {
        async search() {
            const processCodes = ['SMT', 'ASM', 'TST', 'PKG'].filter((code) => syn.$l.get(`chkProcess${code}`).checked);
            if (processCodes.length == 0) {
                syn.$w.alert('공정을 하나 이상 선택하세요');
                return;
            }

            const control = syn.uicontrols.$filtertagtextlist;
            const filters = [
                ...control.getValue('ftlFilter'),
                ...control.getNormalText('ftlFilter').map((item) => ({ groupID: 'WorkOrderNo', logic: 'OR', operator: 'contains', key: item.key, value: item.value }))
            ];
            const result = await $mes.call({
                functionID: 'LD02',
                values: { DefectYN: syn.$l.get('chkDefect').checked ? 'Y' : '', ProcessCodes: processCodes.join(','), Filters: JSON.stringify(filters) },
                outputs: ['Grid']
            });
            if (result) {
                syn.uicontrols.$auigrid.setValue('grdResult', result[0]);
                $mes.updateGridState('grdResult', 'lblResultCount', 'divResultEmpty');
            }
        }
    }
};
