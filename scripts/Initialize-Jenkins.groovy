import jenkins.model.Jenkins
import hudson.plugins.git.GitSCM
import hudson.plugins.git.UserRemoteConfig
import hudson.plugins.git.BranchSpec
import org.jenkinsci.plugins.workflow.job.WorkflowJob
import org.jenkinsci.plugins.workflow.cps.CpsScmFlowDefinition

// Настраиваем исполнителя и Pipeline, сохраняя пользователей и историю Jenkins.
def instance = Jenkins.get()
instance.setNumExecutors(1)
instance.setLabelString('windows-lab10')
if (instance.getItem('riot-lab10') != null) {
    instance.save()
    return
}
def url = 'https://github.com/Ancr33z/riot-lab10.git'
def scm = new GitSCM([new UserRemoteConfig(url, null, null, null)],
    [new BranchSpec('*/main')], false, [], null, null, [])
def job = instance.createProject(WorkflowJob, 'riot-lab10')
def definition = new CpsScmFlowDefinition(scm, 'Jenkinsfile')
definition.setLightweight(false)
job.setDefinition(definition)
job.setDescription('ЛР10. Автосервис. Checkout → Restore → Build → Test → Package → Deploy.')
job.save()
instance.save()
