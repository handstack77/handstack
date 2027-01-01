'use strict';
let $DMO000 = {
    prop: {
        moduleIDs: ['erp', 'mes', 'wms', 'scm', 'acc', 'bia']
    },

    transaction: {
        LD01: {
            inputs: [{ type: 'Row', dataFieldID: 'MainForm' }],
            outputs: [{ type: 'Grid', dataFieldID: 'Event' }],
            callback() {
                $demo.updateGridState('grdEvent', 'lblEventCount', 'divEventEmpty');
            }
        }
    },

    hook: {
        async pageLoad() {
            syn.$w.serviceClientException = (title, message, stack) => $demo.showError(stack || message);
            await $this.method.renderModules();
            $this.method.loadEvents();
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.loadEvents();
        }
    },

    method: {
        async renderModules() {
            const menus = (await Promise.all($this.prop.moduleIDs.map((moduleID) => $demo.loadMenu(moduleID)))).filter((menu) => menu != null);
            const container = syn.$l.get('divModules');
            container.innerHTML = menus.map((menu) => `
                <div class="col-12 col-md-6 col-xl-4">
                    <div class="card">
                        <div class="card-body">
                            <div class="d-flex align-items-center">
                                <span class="avatar me-3"><i class="f:24 ti ti-${menu.icon}" aria-hidden="true"></i></span>
                                <div>
                                    <h3 class="card-title mb-1">${menu.title}</h3>
                                    <div class="text-secondary">${menu.description}</div>
                                </div>
                            </div>
                        </div>
                        <div class="card-footer p-2 text-end">
                            <div class="btn-list justify-content-end">
                                <button type="button" class="btn bg-muted-lt" data-module="${menu.moduleID}"><i class="f:20 mr:4 ti ti-database-import" aria-hidden="true"></i>표본 데이터 초기화</button>
                                <a class="btn btn-primary" href="/view/${menu.projectID}/${menu.projectID}000.html">열기</a>
                            </div>
                        </div>
                    </div>
                </div>`).join('');
            container.querySelectorAll('button[data-module]').forEach((button) => {
                button.addEventListener('click', () => $this.method.resetModule(button.dataset.module));
            });
        },

        resetModule(moduleID) {
            const menu = $demo.menus[moduleID];
            $demo.confirm(`${menu.title}에 입력한 자료를 모두 지우고 표본 데이터로 되돌릴까요?`, '표본 데이터 초기화', async () => {
                const result = await $demo.call({ projectID: menu.projectID, ...menu.reset, commandType: 'W', outputs: ['Form'] });
                if (result) {
                    syn.$w.notify('success', `${menu.title} 표본 데이터를 준비했습니다`);
                    $this.method.loadEvents();
                }
            });
        },

        async loadEvents() {
            const [state] = await $demo.call({ functionID: 'GD01', outputs: ['Form'] }) || [];
            if (state && state.ReadyYN == 'Y') {
                syn.$w.transactionAction('LD01');
            }
            else {
                $demo.updateGridState('grdEvent', 'lblEventCount', 'divEventEmpty');
            }
        }
    }
};
