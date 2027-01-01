'use strict';
let $MES010 = {
    hook: {
        pageLoad() {
            $demo.start('mes', () => $this.method.load());
        }
    },

    event: {
        btnSearch_click() {
            $this.method.explode();
        },

        treBom_click(evt, data) {
            const item = data.node ? data.node.data : null;
            if (item) {
                syn.$l.get('lblNode').textContent = `${item.ItemCode}: 상위 품목 1개에 ${$demo.number(item.UnitQty)}개, 모두 ${$demo.number(item.RequiredQty)}개 필요`;
            }
        }
    },

    method: {
        async load() {
            const [items] = await $demo.call({ functionID: 'LD01', outputs: ['Grid'] }) || [[]];
            syn.$l.get('ddlItemCode').replaceChildren(...items.map((item) => new Option(`${item.ItemCode} ${item.ItemName} (${item.ItemTypeName})`, item.ItemCode)));
            syn.$l.get('ddlItemCode').value = 'FG-300';
            await $this.method.explode();
        },

        async explode() {
            const planQty = Number(syn.$l.get('txtPlanQty').value);
            if (Number.isInteger(planQty) == false || planQty <= 0) {
                syn.$w.alert('생산 수량은 1 이상의 정수로 입력하세요');
                return;
            }

            const result = await $demo.call({ functionID: 'GD01', values: { ItemCode: syn.$l.get('ddlItemCode').value, PlanQty: planQty }, outputs: ['Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [bom, routing, materials] = result;
            syn.uicontrols.$tree.setValue('treBom', bom);
            syn.uicontrols.$tree.expandAll('treBom');
            syn.uicontrols.$opengrid.setValue('grdRouting', routing);
            syn.uicontrols.$opengrid.setValue('grdMaterial', materials);
            syn.$l.get('lblNode').textContent = '항목을 선택하면 소요량을 표시합니다';
        }
    }
};
