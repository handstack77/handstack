'use strict';
let $ABR010 = {
    prop: {
        serverApiUrl: '/apibridge/api/server'
    },

    hook: {
        pageLoad() {
            $this.method.loadServers();
        }
    },

    event: {
        btnSearch_click(evt) {
            $this.method.loadServers();
        },

        btnStart_click(evt) {
            $this.method.runManagement('start', '시작');
        },

        btnStop_click(evt) {
            $this.method.runManagement('stop', '중지');
        },

        btnRestart_click(evt) {
            $this.method.runManagement('restart', '재시작');
        },

        btnDrain_click(evt) {
            $this.method.runManagement('drain', '트래픽 빼기');
        },

        btnResume_click(evt) {
            $this.method.runManagement('resume', '트래픽 복구');
        },

        btnLogs_click(evt) {
            if ($this.method.hasServerID() == true) {
                $this.method.loadLogs();
            }
        },

        grdServers_afterSelectionEnd(elID, rowIndex, columnIndex, dataField, value) {
            if (rowIndex > -1) {
                const serverID = syn.uicontrols.$auigrid.getDataAtCell('grdServers', rowIndex, 'ServerID');
                syn.$l.get('txtServerID').value = serverID || '';
            }
        }
    },

    method: {
        async loadServers() {
            const result = await $this.method.requestServerApi('GET', 'list');
            if (result.error) {
                return;
            }

            syn.uicontrols.$auigrid.setValue('grdServers', Array.isArray(result.data) == true ? result.data : []);
        },

        async loadLogs() {
            const result = await $this.method.requestServerApi('GET', 'logs', {
                serverID: syn.$l.get('txtServerID').value,
                source: syn.$l.get('ddlSource').value,
                lines: syn.$l.get('ddlLines').value
            });

            if (result.error) {
                return;
            }

            const lines = result.data && Array.isArray(result.data.Lines) == true ? result.data.Lines : [];
            syn.uicontrols.$auigrid.setValue('grdLogs', lines.map((text, index) => ({ LineNo: index + 1, Text: text })));
        },

        hasServerID() {
            if ($string.isNullOrEmpty(syn.$l.get('txtServerID').value) == true) {
                syn.$w.alert('목록에서 서버를 선택하세요.');
                return false;
            }

            return true;
        },

        runManagement(action, actionName) {
            if ($this.method.hasServerID() == false) {
                return;
            }

            const serverID = syn.$l.get('txtServerID').value;
            const alertOptions = $object.clone(syn.$w.alertOptions);
            alertOptions.icon = 'question';
            alertOptions.buttonType = '3';
            syn.$w.alert(`'${serverID}' 서버를 ${actionName}하시겠습니까?`, `${actionName} 확인`, alertOptions, async (result) => {
                if (result == 'Yes') {
                    const response = await $this.method.requestServerApi('POST', action, { serverID: serverID }, `${actionName} 요청 처리 중...`);
                    if (!response.error) {
                        syn.$w.notify('success', `${actionName} 요청을 처리했습니다.`);
                    }

                    await $this.method.loadServers();
                }
            });
        },

        async requestServerApi(method, action, parameters, progressMessage) {
            const query = new URLSearchParams(parameters || {}).toString();
            const url = `${$this.prop.serverApiUrl}/${action}${query ? `?${query}` : ''}`;
            const result = { data: null, error: null };

            if (progressMessage && syn.$w.progressMessage) {
                syn.$w.progressMessage(progressMessage);
            }

            try {
                const response = await syn.$r.httpFetch(url).send(method == 'POST' ? {} : null, { method: method });
                if (response && $object.isNullOrUndefined(response.error) == false) {
                    result.error = $this.method.toErrorMessage(response.error);
                }
                else {
                    result.data = response;
                }
            }
            catch (error) {
                result.error = `apibridge 관리 API 호출 오류: ${error.message}`;
            }
            finally {
                if (progressMessage && syn.$w.closeProgress) {
                    syn.$w.closeProgress();
                }
            }

            if (result.error) {
                syn.$w.alert(result.error);
            }

            return result;
        },

        toErrorMessage(error) {
            const text = String(error || '');
            const statusMatch = /^status: (\d+), text: ([\s\S]*)$/.exec(text);
            if (statusMatch == null) {
                return text;
            }

            const status = Number(statusMatch[1]);
            const body = statusMatch[2];
            if (status == 401) {
                return 'apibridge 관리 API 권한이 없습니다. ack와 같은 PC에서 열거나, 이 PC의 IP를 apibridge module.json의 AllowClientIP에 추가하세요.';
            }

            let message = body;
            try {
                const parsed = JSON.parse(body);
                message = parsed.Message || parsed.message || parsed.title || body;
            }
            catch {
            }

            return `${status}: ${message}`;
        }
    }
}
