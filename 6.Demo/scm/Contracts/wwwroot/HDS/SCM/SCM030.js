'use strict';
let $SCM030 = {
    prop: {
        node: null
    },

    transaction: {
        MD01: {
            inputs: [{ type: 'List', dataFieldID: 'Supply' }],
            outputs: [],
            callback() {
                syn.$w.notify('success', '공급 조건을 저장했습니다');
                $this.method.loadTree();
                $this.method.loadDetail();
            }
        }
    },

    hook: {
        pageLoad() {
            $demo.start('scm', () => $this.method.loadTree());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.loadTree();
        },

        btnExpand_click() {
            syn.uicontrols.$tree.expandAll('tvlSupply');
        },

        btnCollapse_click() {
            syn.uicontrols.$tree.collapseAll('tvlSupply');
            syn.uicontrols.$tree.expendLevel('tvlSupply', 2);
        },

        txtFilter_input() {
            const keyword = syn.$l.get('txtFilter').value.trim();
            if (keyword == '') {
                syn.uicontrols.$tree.clearFilter('tvlSupply');
            }
            else {
                syn.uicontrols.$tree.filterNodes('tvlSupply', (node) => node.title.includes(keyword));
            }
        },

        tvlSupply_activate(evt, data) {
            if (data.node.data.NodeType != 'ROOT') {
                $this.prop.node = data.node.data;
                $this.method.loadDetail();
            }
        },

        btnDisrupt_click() {
            const reason = syn.$l.get('txtReason').value.trim();
            if (reason == '') {
                syn.$w.alert('중단 사유를 입력하세요');
                return;
            }

            $this.method.changeStatus('DISRUPTED', reason);
        },

        btnRestore_click() {
            $this.method.changeStatus('ACTIVE', '');
        },

        btnSave_click() {
            const rows = syn.uicontrols.$opengrid.getGridData('grdSupply');
            const isInvalid = rows.some((row) => [row.ShareRate, row.LeadTimeDays].some((value) => Number.isInteger(Number(value)) == false || Number(value) < 0) || Number(row.ShareRate) > 100);
            if (isInvalid) {
                syn.$w.alert('공급 비율은 0에서 100, 조달 일수는 0 이상의 정수로 입력하세요');
                return;
            }

            syn.$w.transactionAction('MD01');
        }
    },

    method: {
        async loadTree() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Grid'] });
            if (result) {
                syn.uicontrols.$tree.setValue('tvlSupply', result[0]);
                syn.uicontrols.$tree.expendLevel('tvlSupply', 4);
                $this.event.txtFilter_input();
            }
        },

        async loadDetail() {
            const node = $this.prop.node;
            const isSite = node.NodeType == 'SITE';
            const result = await $demo.call({
                functionID: isSite ? 'GD01' : 'GD02',
                values: isSite ? { SiteCode: node.NodeCode } : { ItemCode: node.NodeCode },
                outputs: ['Form', 'Grid'],
                noProgress: true
            });
            if (result == null || $this.prop.node != node) {
                return;
            }

            const [detail, supplies] = result;
            syn.$l.get('divSelectGuide').classList.add('hidden');
            syn.$l.get('divDetail').classList.remove('hidden');
            syn.$l.get('divSiteAction').classList.toggle('hidden', isSite == false);
            syn.$l.get('lblDetailTitle').textContent = isSite ? detail.SiteName : detail.ItemName;
            const badge = syn.$l.get('lblSiteStatus');
            badge.textContent = isSite == false ? { FG: '제품', SF: '반제품', RM: '원재료' }[detail.ItemType] : detail.Status == 'ACTIVE' ? '정상' : '공급 중단';
            badge.className = `badge ms-2 ${isSite && detail.Status != 'ACTIVE' ? 'bg-red-lt' : 'bg-blue-lt'}`;
            const facts = isSite
                ? { '거점 코드': detail.SiteCode, '단계': `${detail.Tier}차`, '지역': detail.Region, '중단 사유': detail.StatusReason || '없음', '변경 일시': detail.UpdatedAt }
                : { '품목 코드': detail.ItemCode, '현재고': $demo.number(detail.OnHand), '안전재고': $demo.number(detail.SafetyStock), '제품 수요': $demo.number(detail.DemandQty) };
            syn.$l.get('divFacts').replaceChildren(...Object.entries(facts).map(([title, content]) => $this.method.createFact(title, content)));
            if (isSite) {
                syn.$l.get('txtReason').value = detail.StatusReason;
                syn.$l.get('btnDisrupt').disabled = detail.Status != 'ACTIVE';
                syn.$l.get('btnRestore').disabled = detail.Status == 'ACTIVE';
            }

            syn.uicontrols.$opengrid.setValue('grdSupply', supplies);
            $demo.toggleEmpty('grdSupply', 'divSupplyEmpty', supplies.length == 0);
            syn.$l.get('btnSave').disabled = supplies.length == 0;
        },

        createFact(title, content) {
            const fact = document.createElement('div');
            fact.className = 'datagrid-item';
            fact.append(document.createElement('div'), document.createElement('div'));
            fact.children[0].className = 'datagrid-title';
            fact.children[0].textContent = title;
            fact.children[1].className = 'datagrid-content';
            fact.children[1].textContent = content;
            return fact;
        },

        async changeStatus(status, reason) {
            const values = { SiteCode: $this.prop.node.NodeCode, Status: status, StatusReason: reason };
            if (await $demo.call({ functionID: 'UD01', values: values, outputs: ['Form'] })) {
                syn.$w.notify('success', status == 'ACTIVE' ? '공급을 재개했습니다' : '공급 중단을 등록했습니다. 조달 계획을 다시 계산하세요');
                $this.method.loadTree();
                $this.method.loadDetail();
            }
        }
    }
};
