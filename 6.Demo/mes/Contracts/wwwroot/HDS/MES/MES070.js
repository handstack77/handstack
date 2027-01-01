'use strict';
let $MES070 = {
    prop: {
        logs: []
    },

    hook: {
        pageLoad() {
            $demo.start('mes', async () => {
                const menu = await $demo.loadMenu('mes');
                syn.$l.get('ddlTransactionID').replaceChildren(new Option('전체', ''), ...menu.screens.map((screen) => new Option(`${screen.screenID} ${screen.title}`, screen.screenID)));
                $this.method.search();
            });
        }
    },

    event: {
        btnSearch_click() {
            $this.method.search();
        },

        grdLog_rowClick(elID, rowIndex, row) {
            syn.$l.get('lblGlobalID').textContent = row.GlobalID;
            syn.$l.get('preMessage').textContent = '처리 단계를 선택하세요';
            $this.method.loadSteps(row.GlobalID);
        },

        async grdStep_rowClick(elID, rowIndex, row) {
            const details = await $this.method.request('detail', { logNo: row.LogNo, logDate: row.LogDate });
            if (details && details.length > 0) {
                syn.$l.get('preMessage').textContent = $this.method.format(details[0].Message);
            }
        }
    },

    method: {
        async request(action, values) {
            const response = await fetch(`/logger/api/log/${action}?${new URLSearchParams({ applicationID: syn.Config.ApplicationID, ...values })}`);
            const notice = syn.$l.get('divLogNotice');
            notice.classList.toggle('hidden', response.ok);
            if (response.ok == false) {
                notice.textContent = response.status == 404
                    ? 'logger 모듈이 실행 중이 아닙니다. --modules에 logger를 넣고 서버를 다시 시작하세요.'
                    : '로그 조회가 거부되었습니다. 서버와 같은 컴퓨터에서 열거나 logger 모듈의 AllowClientIP에 이 컴퓨터를 추가하세요.';
                return null;
            }

            return response.json();
        },

        async search() {
            const logDate = syn.uicontrols.$datepicker.getValue('dtpLogDate');
            const logs = await $this.method.request('list', {
                projectID: 'MES',
                transactionID: syn.$l.get('ddlTransactionID').value,
                serviceID: syn.$l.get('txtServiceID').value.trim().toUpperCase(),
                startedAt: `${logDate} 00:00:00`,
                endedAt: `${logDate} 23:59:59`
            }) || [];
            const groups = Map.groupBy(logs, (log) => log.GlobalID);
            syn.uicontrols.$opengrid.setValue('grdLog', [...groups.values()].map((items) => ({
                ...items.at(-1),
                ResultName: items.some((item) => item.Acknowledge == 'N') ? '실패' : '성공',
                StepCount: items.length
            })));
            $demo.updateGridState('grdLog', 'lblLogCount', 'divLogEmpty');
            syn.uicontrols.$opengrid.clear('grdStep');
            syn.$l.get('lblGlobalID').textContent = '거래를 선택하세요';
            syn.$l.get('preMessage').textContent = '처리 단계를 선택하세요';
        },

        async loadSteps(globalID) {
            const logs = await $this.method.request('list', { globalID }) || [];
            const flowNames = { I: '요청', O: '응답', N: '메시지' };
            syn.uicontrols.$opengrid.setValue('grdStep', logs.sort((a, b) => a.LogNo - b.LogNo).map((log) => ({
                ...log,
                FlowName: flowNames[log.Flow] || log.Flow,
                ResultName: log.Acknowledge == 'N' ? '실패' : '성공',
                TargetName: `${log.TransactionID} ${log.ServiceID}`
            })));
        },

        format(message) {
            try {
                return JSON.stringify(JSON.parse(message), null, 2);
            }
            catch {
                return message;
            }
        }
    }
};
