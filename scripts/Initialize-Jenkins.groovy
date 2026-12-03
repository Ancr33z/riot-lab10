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
def url = System.getenv('LAB10_GIT_URL') ?: 'git://127.0.0.1:9418/lab10.git'
def scm = new GitSCM([new UserRemoteConfig(url, null, null, null)],
    [new BranchSpec('*/main')], false, [], null, null, [])
def job = instance.getItem('riot-lab10') ?: instance.createProject(WorkflowJob, 'riot-lab10')
def definition = new CpsScmFlowDefinition(scm, 'Jenkinsfile')
definition.setLightweight(false)
job.setDefinition(definition)
job.setDescription('ЛР10. Автосервис. Checkout → Restore → Build → Test → Package → Deploy.')
job.save()
instance.save()
