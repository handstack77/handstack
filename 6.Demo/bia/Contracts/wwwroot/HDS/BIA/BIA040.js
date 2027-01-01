'use strict';
let $BIA040 = {
    prop: {
        report: null,
        facts: '',
        commentSource: 'MANUAL',
        savedComment: '',
        sourceNames: { MANUAL: '직접 작성', RULE: '규칙 초안', LLM: 'AI 초안' }
    },

    hook: {
        pageLoad() {
            $bia.start('bia', async () => {
                await $bia.loadMonths('ddlReportMonth', true);
                syn.$l.get('txtComment').addEventListener('input', () => $this.method.checkNumbers());
                await $this.method.loadList();
                const reportNo = syn.$r.query('reportNo');
                if ($string.isNullOrEmpty(reportNo) == false) {
                    await $this.method.loadReport(reportNo);
                }
            });
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.leave(() => $this.method.loadList());
        },

        grdReport_cellClick({ item: row }) {
            $this.method.leave(() => $this.method.loadReport(row.ReportNo));
        },

        btnCreate_click() {
            $this.method.leave(async () => {
                const [result] = await $bia.call({ functionID: 'MD01', values: { ReportMonth: syn.$l.get('ddlReportMonth').value }, outputs: ['Form'] }) || [];
                if (result) {
                    syn.$w.notify('success', `보고서 ${result.ReportNo}을(를) 만들었습니다`);
                    await $this.method.loadList();
                    await $this.method.loadReport(result.ReportNo);
                }
            });
        },

        btnRuleDraft_click() {
            $this.method.replaceComment(() => $this.method.applyRuleDraft());
        },

        btnAIDraft_click() {
            $this.method.replaceComment(() => $this.method.applyAIDraft());
        },

        async btnSave_click() {
            if (await $this.method.saveComment()) {
                syn.$w.notify('success', '해설을 저장했습니다');
            }
        },

        btnIssue_click() {
            const report = $this.prop.report;
            $bia.confirm(`${report.ReportMonth} 보고서를 발행할까요? 발행하면 숫자와 해설, 이 달의 목표를 바꿀 수 없습니다.`, '보고서 발행', async () => {
                if (await $this.method.saveComment() && await $bia.call({ functionID: 'UD02', values: { ReportNo: report.ReportNo } })) {
                    syn.$w.notify('success', '보고서를 발행했습니다');
                    await $this.method.loadList();
                    await $this.method.loadReport(report.ReportNo);
                }
            });
        },

        btnDelete_click() {
            const report = $this.prop.report;
            $bia.confirm(`작성 중인 ${report.ReportMonth} 보고서를 삭제할까요?`, '보고서 삭제', async () => {
                if (await $bia.call({ functionID: 'DD01', values: { ReportNo: report.ReportNo } })) {
                    syn.$w.notify('success', '보고서를 삭제했습니다');
                    $this.method.loadList();
                }
            });
        },

        btnPrint_click() {
            $this.method.leave(() => {
                location.href = `/view/BIA/BIA041.html?reportNo=${encodeURIComponent($this.prop.report.ReportNo)}`;
            });
        }
    },

    method: {
        leave(action) {
            const report = $this.prop.report;
            if (report && report.Status == 'DRAFT' && syn.$l.get('txtComment').value != $this.prop.savedComment) {
                $bia.confirm('저장하지 않은 해설이 있습니다. 저장하지 않고 이동할까요?', '해설 저장 안 함', action);
                return;
            }

            action();
        },

        replaceComment(action) {
            if (syn.$l.get('txtComment').value.trim() != '') {
                $bia.confirm('지금 입력한 해설을 초안으로 바꿀까요?', '초안 만들기', action);
                return;
            }

            action();
        },

        showReport(visible) {
            syn.$l.get('divReport').classList.toggle('hidden', visible == false);
            syn.$l.get('divReportSelect').classList.toggle('hidden', visible);
            if (visible) {
                AUIGrid.resize('#grdKpi');
            }
        },

        async loadList() {
            const [reports] = await $bia.call({ functionID: 'LD01', outputs: ['Grid'] }) || [];
            if (reports) {
                syn.uicontrols.$auigrid.setValue('grdReport', reports);
                $bia.updateGridState('grdReport', 'lblReportCount', 'divReportEmpty');
                $this.prop.report = null;
                $this.method.showReport(false);
            }
        },

        async loadReport(reportNo) {
            const [report, kpis] = await $bia.call({ functionID: 'GD01', values: { ReportNo: reportNo }, outputs: ['Form', 'Grid', 'Grid'] }) || [];
            if (report == null || report.ReportNo === undefined) {
                return;
            }

            const isDraft = report.Status == 'DRAFT';
            $this.prop.report = report;
            $this.prop.facts = '';
            $this.method.showReport(true);
            syn.$l.get('lblReportTitle').textContent = `${report.ReportMonth} 월간 보고서 (${report.RevisionName})`;
            syn.$l.get('lblReportStatus').textContent = report.StatusName;
            syn.uicontrols.$auigrid.setValue('grdKpi', kpis.map((kpi) => ({
                ...kpi,
                ActualText: $bia.format(kpi.ActualValue, kpi.Unit),
                TargetText: $bia.format(kpi.TargetValue, kpi.Unit),
                PrevText: $bia.format(kpi.PrevValue, kpi.Unit),
                StatusName: $bia.statusName(kpi)
            })));
            $this.method.setNotice('');
            $this.method.setComment(report.CommentText, report.CommentSource);
            $this.prop.savedComment = report.CommentText;
            syn.$l.get('txtComment').readOnly = isDraft == false;
            syn.$l.get('divDraft').classList.toggle('hidden', isDraft == false);
            ['btnSave', 'btnIssue', 'btnDelete'].forEach((id) => syn.$l.get(id).classList.toggle('hidden', isDraft == false));
            syn.$l.get('lblFacts').closest('details').classList.toggle('hidden', isDraft == false);
            if (isDraft) {
                await $this.method.loadFacts();
            }
            $this.method.checkNumbers();
        },

        async loadFacts() {
            const [facts] = await $bia.call({ functionID: 'GD02', values: { ReportNo: $this.prop.report.ReportNo }, outputs: ['Form'] }) || [];
            if (facts) {
                $this.prop.facts = facts.FactsText;
                syn.$l.get('lblFacts').textContent = facts.FactsText;
            }

            return facts;
        },

        setComment(text, source) {
            $this.prop.commentSource = source;
            syn.$l.get('txtComment').value = text;
            syn.$l.get('lblCommentSource').textContent = text == '' ? '' : `(${$this.prop.sourceNames[source]})`;
        },

        setNotice(text) {
            const notice = syn.$l.get('divDraftNotice');
            notice.textContent = text;
            notice.classList.toggle('hidden', text == '');
        },

        async applyRuleDraft() {
            const facts = await $this.method.loadFacts();
            if (facts) {
                $this.method.setComment(facts.RuleText, 'RULE');
                $this.method.checkNumbers();
            }
        },

        async applyAIDraft() {
            const button = syn.$l.get('btnAIDraft');
            const showError = syn.$w.serviceClientException;
            button.disabled = true;
            $this.method.setNotice('AI가 초안을 쓰고 있습니다. 최대 90초가 걸립니다.');
            const result = await new Promise((resolve) => {
                syn.$w.serviceClientException = (title, message, stack) => {
                    syn.$l.eventLog('BIA040.GP01', stack || message, 'Warning');
                    if (syn.$w.domainTransactionLoaderEnd) {
                        syn.$w.domainTransactionLoaderEnd();
                    }
                    resolve(null);
                };
                $bia.call({ functionID: 'GP01', commandType: 'P', values: { ReportNo: $this.prop.report.ReportNo, Focus: syn.$l.get('txtFocus').value }, outputs: ['Form'] }).then(resolve, () => resolve(null));
            });
            syn.$w.serviceClientException = showError;
            button.disabled = false;

            const draft = result && result[0] ? String(result[0].PromptResult || '').trim() : '';
            if (draft == '') {
                await $this.method.applyRuleDraft();
                $this.method.setNotice('AI에 연결하지 못해 규칙으로 만든 초안을 넣었습니다. prompter 모듈의 LLM4 설정과 로그를 확인하세요.');
                return;
            }

            $this.prop.facts = result[0].FactsText;
            syn.$l.get('lblFacts').textContent = $this.prop.facts;
            $this.method.setNotice('');
            $this.method.setComment(draft, 'LLM');
            $this.method.checkNumbers();
        },

        checkNumbers() {
            const container = syn.$l.get('divCheck');
            const text = syn.$l.get('txtComment').value;
            if ($this.prop.facts == '' || text.trim() == '') {
                container.textContent = '';
                return;
            }

            const numbers = (value) => (value.match(/\d[\d,]*(?:\.\d+)?/g) || []).map((item) => Number(item.replaceAll(',', '')));
            const known = new Set(numbers($this.prop.facts));
            const unknown = [...new Set(numbers(text).filter((item) => known.has(item) == false))];
            container.className = `mt-2 ${unknown.length == 0 ? 'text-secondary' : 'alert alert-warning'}`;
            container.textContent = unknown.length == 0 ? '해설의 숫자가 모두 근거에 있습니다.' : `근거에 없는 숫자가 있습니다. 확인하세요: ${unknown.map((item) => item.toLocaleString('ko-KR')).join(', ')}`;
        },

        async saveComment() {
            const text = syn.$l.get('txtComment').value.trim();
            const result = await $bia.call({ functionID: 'UD01', values: { ReportNo: $this.prop.report.ReportNo, CommentText: text, CommentSource: $this.prop.commentSource } });
            if (result == null) {
                return false;
            }

            syn.$l.get('txtComment').value = text;
            $this.prop.savedComment = text;
            return true;
        }
    }
};
